using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class VatRegisterAdr069 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DeductionPercent",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EventKind",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "varchar(16)",
                nullable: false,
                defaultValue: "Regular",
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRate",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "decimal(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExclusionReason",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "varchar(16)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<bool>(
                name: "ExportToJpk",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "IssueDate",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KsefMarker",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "varchar(64)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ManualChangedAtUtc",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "datetimeoffset(7)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MarginNote",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MarginPurchaseValue",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ProportionPercent",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "ProportionYear",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReceivedDate",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ReduceNetAmount",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RelatedEntryId",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SaleDate",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VatRegisterId",
                schema: "doc",
                table: "VatRegisterEntries",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AlterColumn<string>(
                name: "Field",
                schema: "doc",
                table: "VatRegisterAmounts",
                type: "varchar(32)",
                nullable: false,
                collation: "Latin1_General_100_BIN2",
                oldClrType: typeof(string),
                oldType: "varchar(16)",
                oldCollation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "BuyerNetField",
                schema: "ref",
                table: "VatFaMappings",
                type: "varchar(32)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "BuyerVatField",
                schema: "ref",
                table: "VatFaMappings",
                type: "varchar(32)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "NetSubsetField",
                schema: "ref",
                table: "VatFaMappings",
                type: "varchar(32)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<bool>(
                name: "OutsideJpk",
                schema: "ref",
                table: "VatFaMappings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "DefaultPurchaseVatRegisterId",
                schema: "doc",
                table: "DocumentKinds",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefaultSaleVatRegisterId",
                schema: "doc",
                table: "DocumentKinds",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JpkNoKsefMarker",
                schema: "doc",
                table: "DocumentKinds",
                type: "varchar(8)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "JpkProofCode",
                schema: "doc",
                table: "DocumentKinds",
                type: "varchar(8)",
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<bool>(
                name: "JpkMergeEntryParts",
                schema: "core",
                table: "CompanyProfile",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "VatDeductionProportions",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Year = table.Column<short>(type: "smallint", nullable: false),
                    PreliminaryPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    FinalPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatDeductionProportions", x => x.Id);
                    table.CheckConstraint("CK_VatDeductionProportions_Percent", "([PreliminaryPercent] IS NULL OR [PreliminaryPercent] BETWEEN 0 AND 100) AND ([FinalPercent] IS NULL OR [FinalPercent] BETWEEN 0 AND 100)");
                    table.CheckConstraint("CK_VatDeductionProportions_Year", "[Year] BETWEEN 2000 AND 9999");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisterCoverage",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    Register = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterCoverage", x => x.Id);
                    table.CheckConstraint("CK_VatRegisterCoverage_Register", "[Register] IN ('Sale','Purchase')");
                    table.ForeignKey(
                        name: "FK_VatRegisterCoverage_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisterEntryBases",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntryId = table.Column<int>(type: "int", nullable: false),
                    VatCategoryId = table.Column<int>(type: "int", nullable: false),
                    VatRateId = table.Column<int>(type: "int", nullable: true),
                    NetAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    VatAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterEntryBases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VatRegisterEntryBases_VatCategories_VatCategoryId",
                        column: x => x.VatCategoryId,
                        principalSchema: "ref",
                        principalTable: "VatCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_VatRegisterEntryBases_VatRates_VatRateId",
                        column: x => x.VatRateId,
                        principalSchema: "ref",
                        principalTable: "VatRates",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_VatRegisterEntryBases_VatRegisterEntries_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterEntries",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisterEntryLines",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntryId = table.Column<int>(type: "int", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: true),
                    Ordinal = table.Column<int>(type: "int", nullable: false),
                    LineUid = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NetAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    VatAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    VatCategoryId = table.Column<int>(type: "int", nullable: true),
                    VatRateId = table.Column<int>(type: "int", nullable: true),
                    IsBeforeCorrection = table.Column<bool>(type: "bit", nullable: false),
                    ExchangeRate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    ExchangeRateSource = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    NetAmountPln = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    VatAmountPln = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterEntryLines", x => x.Id);
                    table.CheckConstraint("CK_VatRegisterEntryLines_Ordinal", "[Ordinal] >= 1");
                    table.CheckConstraint("CK_VatRegisterEntryLines_RateSource", "[ExchangeRateSource] IS NULL OR [ExchangeRateSource] IN ('Line','Document','Manual')");
                    table.ForeignKey(
                        name: "FK_VatRegisterEntryLines_VatCategories_VatCategoryId",
                        column: x => x.VatCategoryId,
                        principalSchema: "ref",
                        principalTable: "VatCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_VatRegisterEntryLines_VatRates_VatRateId",
                        column: x => x.VatRateId,
                        principalSchema: "ref",
                        principalTable: "VatRates",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_VatRegisterEntryLines_VatRegisterEntries_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterEntries",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisterEntryMarginSources",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntryId = table.Column<int>(type: "int", nullable: false),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisterEntryMarginSources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VatRegisterEntryMarginSources_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_VatRegisterEntryMarginSources_VatRegisterEntries_EntryId",
                        column: x => x.EntryId,
                        principalSchema: "doc",
                        principalTable: "VatRegisterEntries",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatRegisters",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Kind = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    DeductionPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    FixedAssets = table.Column<bool>(type: "bit", nullable: false),
                    ApplyProportion = table.Column<bool>(type: "bit", nullable: false),
                    ReduceNetAmount = table.Column<bool>(type: "bit", nullable: false),
                    MarginPurchases = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRegisters", x => x.Id);
                    table.CheckConstraint("CK_VatRegisters_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                    table.CheckConstraint("CK_VatRegisters_DeductionPercent", "[DeductionPercent] IS NULL OR [DeductionPercent] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_VatRegisters_Kind", "[Kind] IN ('Sale','Purchase')");
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "VatRegisters",
                columns: new[] { "Id", "ApplyProportion", "Code", "CreatedAtUtc", "DeductionPercent", "FixedAssets", "IsActive", "Kind", "MarginPurchases", "Name", "ReduceNetAmount", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, false, "SPRZEDAZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, false, true, "Sale", false, "Sprzedaż", true, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, false, "ZAKUP", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 100m, false, true, "Purchase", false, "Zakup", true, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, false, "SAMOCHOD", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 50m, false, true, "Purchase", false, "Samochód", true, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, false, "BEZ_ODLICZENIA", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 0m, false, true, "Purchase", false, "Bez prawa do odliczenia", true, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            // ADR-069 §9: istniejące wiersze pochodzą wyłącznie z importów JPK (ADR-051) — rejestr startowy według
            // kolumny Register, daty dokumentu w chwili migracji (najlepsze dostępne przybliżenie), ExportToJpk = 1
            // (wartość domyślna kolumny) i rodzaj zdarzenia według klasyfikacji N-07 — tylko z danych pliku JPK.
            migrationBuilder.Sql("""
                UPDATE e SET
                    [VatRegisterId] = CASE e.[Register] WHEN 'Sale' THEN 1 ELSE 2 END,
                    [SaleDate] = COALESCE(d.[SaleDate], d.[IssueDate]),
                    [IssueDate] = d.[IssueDate],
                    [ReceivedDate] = d.[ReceivedDate]
                FROM [doc].[VatRegisterEntries] e
                JOIN [doc].[Documents] d ON d.[Id] = e.[DocumentId];

                UPDATE e SET [EventKind] = CASE
                        WHEN e.[Register] = 'Sale' AND m.[Marked] = 1 AND e.[PaymentDueDate] IS NOT NULL AND e.[PaidDate] IS NULL THEN 'BadDebt'
                        WHEN e.[Register] = 'Sale' AND m.[Marked] = 1 AND e.[PaidDate] IS NOT NULL AND e.[PaymentDueDate] IS NULL THEN 'BadDebtPaid'
                        WHEN e.[Register] = 'Purchase' AND a.[OnlyK46] = 1 THEN 'DebtorCorr'
                        WHEN e.[Register] = 'Purchase' AND a.[OnlyK47] = 1 THEN 'DebtorPaid'
                        WHEN m.[Marked] = 0 AND a.[Corrections] = 0 THEN 'Regular'
                        ELSE 'Imported' END
                FROM [doc].[VatRegisterEntries] e
                CROSS APPLY (SELECT CASE WHEN EXISTS (SELECT 1 FROM [doc].[VatRegisterMarkers] x
                    WHERE x.[EntryId] = e.[Id] AND x.[Code] = 'KorektaPodstawyOpodt') THEN 1 ELSE 0 END AS [Marked]) m
                CROSS APPLY (SELECT
                        COUNT(CASE WHEN x.[Field] IN ('K_44', 'K_45', 'K_46', 'K_47') THEN 1 END) AS [Corrections],
                        CASE WHEN COUNT(*) > 0 AND COUNT(*) = COUNT(CASE WHEN x.[Field] = 'K_46' THEN 1 END) THEN 1 ELSE 0 END AS [OnlyK46],
                        CASE WHEN COUNT(*) > 0 AND COUNT(*) = COUNT(CASE WHEN x.[Field] = 'K_47' THEN 1 END) THEN 1 ELSE 0 END AS [OnlyK47]
                    FROM [doc].[VatRegisterAmounts] x WHERE x.[EntryId] = e.[Id]) a;
                """);

            // ADR-069 §5, §9 pkt 4 i 12: podpowiedzi rodzajów dokumentów startowych — tylko gdy rodzaj ma nadal
            // symbol z danych startowych ADR-049 (zmienionych przez użytkownika rodzajów nie ruszamy).
            migrationBuilder.Sql("""
                UPDATE k SET [DefaultSaleVatRegisterId] = 1
                FROM [doc].[DocumentKinds] k
                JOIN (VALUES (1, N'FS'), (2, N'FKS'), (3, N'FZS'), (4, N'FKZS'), (5, N'FRS'), (6, N'FKRS'), (7, N'FUS'),
                             (15, N'RS'), (17, N'RF'), (19, N'NKO'),
                             (8, N'FZ'), (9, N'FKZ'), (10, N'FZZ'), (11, N'FKZZ'), (12, N'FRZ'), (13, N'FKRZ'), (14, N'FUZ'), (25, N'SAD'))
                     s ([Id], [Symbol]) ON s.[Id] = k.[Id] AND s.[Symbol] = k.[Symbol]
                WHERE k.[DefaultSaleVatRegisterId] IS NULL;

                UPDATE k SET [DefaultPurchaseVatRegisterId] = 2
                FROM [doc].[DocumentKinds] k
                JOIN (VALUES (8, N'FZ'), (9, N'FKZ'), (10, N'FZZ'), (11, N'FKZZ'), (12, N'FRZ'), (13, N'FKRZ'), (14, N'FUZ'),
                             (16, N'RZ'), (20, N'NKR'), (25, N'SAD'), (26, N'FRR'), (27, N'FKRR'))
                     s ([Id], [Symbol]) ON s.[Id] = k.[Id] AND s.[Symbol] = k.[Symbol]
                WHERE k.[DefaultPurchaseVatRegisterId] IS NULL;

                UPDATE k SET [JpkProofCode] = s.[Code]
                FROM [doc].[DocumentKinds] k
                JOIN (VALUES (17, N'RF', 'RO'), (18, N'DW', 'WEW'), (26, N'FRR', 'VAT_RR'), (27, N'FKRR', 'VAT_RR'))
                     s ([Id], [Symbol], [Code]) ON s.[Id] = k.[Id] AND s.[Symbol] = k.[Symbol]
                WHERE k.[JpkProofCode] IS NULL;

                UPDATE k SET [JpkNoKsefMarker] = 'BFK'
                FROM [doc].[DocumentKinds] k
                JOIN (VALUES (1, N'FS'), (2, N'FKS'), (3, N'FZS'), (4, N'FKZS'), (5, N'FRS'), (6, N'FKRS'), (7, N'FUS'),
                             (8, N'FZ'), (9, N'FKZ'), (10, N'FZZ'), (11, N'FKZZ'), (12, N'FRZ'), (13, N'FKRZ'), (14, N'FUZ'),
                             (26, N'FRR'), (27, N'FKRR'))
                     s ([Id], [Symbol]) ON s.[Id] = k.[Id] AND s.[Symbol] = k.[Symbol]
                WHERE k.[JpkNoKsefMarker] IS NULL;
                """);

            // ADR-069 §7.5, §9 pkt 9–10: nowe kategorie tylko, gdy kodu nie ma; mapa JPK_V7(3) tylko dla kategorii
            // startowych z niezmienionym kodem (i stawek startowych z niezmienionym kodem) oraz kategorii dodanych
            // tutaj. Wiersz bez stawki obowiązuje dla każdej stawki kategorii, która nie ma własnego wiersza.
            migrationBuilder.Sql("""
                DECLARE @now datetimeoffset(7) = SYSDATETIMEOFFSET();
                DECLARE @euServ int = NULL, @im33a int = NULL;
                IF NOT EXISTS (SELECT 1 FROM [ref].[VatCategories] WHERE [Code] = 'IM_SERV_EU')
                BEGIN
                    INSERT INTO [ref].[VatCategories] ([Code], [Name], [RequiresVatEu], [IsActive], [CreatedAtUtc], [UpdatedAtUtc])
                    VALUES ('IM_SERV_EU', N'Import usług od podatnika VAT z UE (art. 28b)', 0, 1, @now, @now);
                    SET @euServ = CAST(SCOPE_IDENTITY() AS int);
                END;
                IF NOT EXISTS (SELECT 1 FROM [ref].[VatCategories] WHERE [Code] = 'IM_33A')
                BEGIN
                    INSERT INTO [ref].[VatCategories] ([Code], [Name], [RequiresVatEu], [IsActive], [CreatedAtUtc], [UpdatedAtUtc])
                    VALUES ('IM_33A', N'Import towarów rozliczany w deklaracji (art. 33a)', 0, 1, @now, @now);
                    SET @im33a = CAST(SCOPE_IDENTITY() AS int);
                END;
                UPDATE [ref].[VatCategories] SET [Name] = N'Import usług (pozostały)', [UpdatedAtUtc] = @now
                WHERE [Id] = 7 AND [Code] = 'IM_SERV' AND [Name] = N'Import usług';

                INSERT INTO [ref].[VatFaMappings] ([VatCategoryId], [VatRateId], [SchemaVersion], [NetField], [VatField],
                    [NetSubsetField], [BuyerNetField], [BuyerVatField], [AnnotationField], [OutsideJpk], [CreatedAtUtc], [UpdatedAtUtc])
                SELECT c.[Id], m.[Rate], 'JPK_V7(3)', m.[Net], m.[Vat], m.[Subset], m.[BuyerNet], m.[BuyerVat], m.[Annotation], m.[Outside], @now, @now
                FROM (VALUES
                    (1, 'KR', 1, '23', 'K_19', 'K_20', NULL, NULL, NULL, NULL, 0),
                    (1, 'KR', 2, '22', 'K_19', 'K_20', NULL, NULL, NULL, NULL, 0),
                    (1, 'KR', 3, '8', 'K_17', 'K_18', NULL, NULL, NULL, NULL, 0),
                    (1, 'KR', 4, '7', 'K_17', 'K_18', NULL, NULL, NULL, NULL, 0),
                    (1, 'KR', 5, '5', 'K_15', 'K_16', NULL, NULL, NULL, NULL, 0),
                    (1, 'KR', 7, '0', 'K_13', NULL, NULL, NULL, NULL, NULL, 0),
                    (1, 'KR', 8, 'ZW', 'K_10', NULL, NULL, NULL, NULL, NULL, 0),
                    (2, 'WDT', 7, '0', 'K_21', NULL, NULL, NULL, NULL, NULL, 0),
                    (4, 'EX', 7, '0', 'K_22', NULL, NULL, NULL, NULL, NULL, 0),
                    (8, 'OUTSIDE', 9, 'NP', 'K_11', NULL, NULL, NULL, NULL, NULL, 0),
                    (6, 'EU_SERV', 9, 'NP', 'K_11', NULL, 'K_12', NULL, NULL, NULL, 0),
                    (3, 'WNT', NULL, NULL, NULL, NULL, NULL, 'K_23', 'K_24', NULL, 0),
                    (7, 'IM_SERV', NULL, NULL, NULL, NULL, NULL, 'K_27', 'K_28', NULL, 0),
                    (5, 'IM', NULL, NULL, NULL, NULL, NULL, NULL, NULL, 'IMP', 0),
                    (11, 'RC', NULL, NULL, 'K_10', NULL, NULL, 'K_31', 'K_32', NULL, 0),
                    (12, 'MARGIN_TOUR', NULL, NULL, 'SprzedazVAT_Marza', NULL, NULL, NULL, NULL, 'MR_T', 0),
                    (13, 'MARGIN_USED', NULL, NULL, 'SprzedazVAT_Marza', NULL, NULL, NULL, NULL, 'MR_UZ', 0),
                    (14, 'MARGIN_ART', NULL, NULL, 'SprzedazVAT_Marza', NULL, NULL, NULL, NULL, 'MR_UZ', 0),
                    (15, 'MARGIN_ANTIQ', NULL, NULL, 'SprzedazVAT_Marza', NULL, NULL, NULL, NULL, 'MR_UZ', 0),
                    (9, 'OSS', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1),
                    (10, 'TAXI', 6, '4', NULL, NULL, NULL, NULL, NULL, NULL, 1),
                    (@euServ, 'IM_SERV_EU', NULL, NULL, NULL, NULL, NULL, 'K_29', 'K_30', NULL, 0),
                    (@im33a, 'IM_33A', NULL, NULL, NULL, NULL, NULL, 'K_25', 'K_26', 'IMP', 0))
                    m ([Category], [Code], [Rate], [RateCode], [Net], [Vat], [Subset], [BuyerNet], [BuyerVat], [Annotation], [Outside])
                JOIN [ref].[VatCategories] c ON c.[Id] = m.[Category] AND c.[Code] = m.[Code]
                LEFT JOIN [ref].[VatRates] r ON r.[Id] = m.[Rate]
                WHERE (m.[Rate] IS NULL OR r.[Code] = m.[RateCode])
                  AND NOT EXISTS (SELECT 1 FROM [ref].[VatFaMappings] x WHERE x.[VatCategoryId] = c.[Id]
                      AND (x.[VatRateId] = m.[Rate] OR (x.[VatRateId] IS NULL AND m.[Rate] IS NULL)) AND x.[SchemaVersion] = 'JPK_V7(3)');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntries_Period_VatRegisterId",
                schema: "doc",
                table: "VatRegisterEntries",
                columns: new[] { "Period", "VatRegisterId" });

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntries_RelatedEntryId",
                schema: "doc",
                table: "VatRegisterEntries",
                column: "RelatedEntryId",
                filter: "[RelatedEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntries_VatRegisterId",
                schema: "doc",
                table: "VatRegisterEntries",
                column: "VatRegisterId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_VatRegisterEntries_EventKind",
                schema: "doc",
                table: "VatRegisterEntries",
                sql: "[EventKind] IN ('Regular','Correction','BadDebt','BadDebtPaid','DebtorCorr','DebtorPaid','Imported')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_VatRegisterEntries_Exclusion",
                schema: "doc",
                table: "VatRegisterEntries",
                sql: "([ExportToJpk] = 1 AND [ExclusionReason] IS NULL) OR ([ExportToJpk] = 0 AND [ExclusionReason] IN ('NoDeduction','OutsideJpk','Manual'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_VatRegisterEntries_Percent",
                schema: "doc",
                table: "VatRegisterEntries",
                sql: "([DeductionPercent] IS NULL OR [DeductionPercent] BETWEEN 0 AND 100) AND ([ProportionPercent] IS NULL OR [ProportionPercent] BETWEEN 0 AND 100)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_VatRegisterEntries_Related",
                schema: "doc",
                table: "VatRegisterEntries",
                sql: "[RelatedEntryId] IS NULL OR [RelatedEntryId] <> [Id]");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentKinds_DefaultPurchaseVatRegisterId",
                schema: "doc",
                table: "DocumentKinds",
                column: "DefaultPurchaseVatRegisterId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentKinds_DefaultSaleVatRegisterId",
                schema: "doc",
                table: "DocumentKinds",
                column: "DefaultSaleVatRegisterId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DocumentKinds_JpkNoKsefMarker",
                schema: "doc",
                table: "DocumentKinds",
                sql: "[JpkNoKsefMarker] IS NULL OR [JpkNoKsefMarker] IN ('BFK','DI')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DocumentKinds_JpkProofCode",
                schema: "doc",
                table: "DocumentKinds",
                sql: "[JpkProofCode] IS NULL OR [JpkProofCode] IN ('RO','WEW','VAT_RR')");

            migrationBuilder.CreateIndex(
                name: "IX_VatDeductionProportions_Year",
                schema: "core",
                table: "VatDeductionProportions",
                column: "Year",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterCoverage_DocumentId_Register",
                schema: "doc",
                table: "VatRegisterCoverage",
                columns: new[] { "DocumentId", "Register" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryBases_EntryId_VatCategoryId_VatRateId",
                schema: "doc",
                table: "VatRegisterEntryBases",
                columns: new[] { "EntryId", "VatCategoryId", "VatRateId" },
                unique: true,
                filter: "[VatRateId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryBases_VatCategoryId",
                schema: "doc",
                table: "VatRegisterEntryBases",
                column: "VatCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryBases_VatRateId",
                schema: "doc",
                table: "VatRegisterEntryBases",
                column: "VatRateId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryLines_EntryId_Ordinal",
                schema: "doc",
                table: "VatRegisterEntryLines",
                columns: new[] { "EntryId", "Ordinal" });

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryLines_VatCategoryId",
                schema: "doc",
                table: "VatRegisterEntryLines",
                column: "VatCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryLines_VatRateId",
                schema: "doc",
                table: "VatRegisterEntryLines",
                column: "VatRateId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryMarginSources_DocumentId",
                schema: "doc",
                table: "VatRegisterEntryMarginSources",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisterEntryMarginSources_EntryId_DocumentId",
                schema: "doc",
                table: "VatRegisterEntryMarginSources",
                columns: new[] { "EntryId", "DocumentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VatRegisters_Code",
                schema: "ref",
                table: "VatRegisters",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentKinds_VatRegisters_DefaultPurchaseVatRegisterId",
                schema: "doc",
                table: "DocumentKinds",
                column: "DefaultPurchaseVatRegisterId",
                principalSchema: "ref",
                principalTable: "VatRegisters",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentKinds_VatRegisters_DefaultSaleVatRegisterId",
                schema: "doc",
                table: "DocumentKinds",
                column: "DefaultSaleVatRegisterId",
                principalSchema: "ref",
                principalTable: "VatRegisters",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_VatRegisterEntries_VatRegisterEntries_RelatedEntryId",
                schema: "doc",
                table: "VatRegisterEntries",
                column: "RelatedEntryId",
                principalSchema: "doc",
                principalTable: "VatRegisterEntries",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_VatRegisterEntries_VatRegisters_VatRegisterId",
                schema: "doc",
                table: "VatRegisterEntries",
                column: "VatRegisterId",
                principalSchema: "ref",
                principalTable: "VatRegisters",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Wiersze mapy JPK_V7(3) bez nowych kolumn tracą sens; kategorie dodane w Up zostają (mogą być użyte w dokumentach).
            migrationBuilder.Sql("DELETE FROM [ref].[VatFaMappings] WHERE [SchemaVersion] = 'JPK_V7(3)';");

            migrationBuilder.DropForeignKey(
                name: "FK_DocumentKinds_VatRegisters_DefaultPurchaseVatRegisterId",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropForeignKey(
                name: "FK_DocumentKinds_VatRegisters_DefaultSaleVatRegisterId",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropForeignKey(
                name: "FK_VatRegisterEntries_VatRegisterEntries_RelatedEntryId",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_VatRegisterEntries_VatRegisters_VatRegisterId",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropTable(
                name: "VatDeductionProportions",
                schema: "core");

            migrationBuilder.DropTable(
                name: "VatRegisterCoverage",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatRegisterEntryBases",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatRegisterEntryLines",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatRegisterEntryMarginSources",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatRegisters",
                schema: "ref");

            migrationBuilder.DropIndex(
                name: "IX_VatRegisterEntries_Period_VatRegisterId",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropIndex(
                name: "IX_VatRegisterEntries_RelatedEntryId",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropIndex(
                name: "IX_VatRegisterEntries_VatRegisterId",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_VatRegisterEntries_EventKind",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_VatRegisterEntries_Exclusion",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_VatRegisterEntries_Percent",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_VatRegisterEntries_Related",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropIndex(
                name: "IX_DocumentKinds_DefaultPurchaseVatRegisterId",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropIndex(
                name: "IX_DocumentKinds_DefaultSaleVatRegisterId",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DocumentKinds_JpkNoKsefMarker",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DocumentKinds_JpkProofCode",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropColumn(
                name: "DeductionPercent",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "EventKind",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "ExchangeRate",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "ExclusionReason",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "ExportToJpk",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "IssueDate",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "KsefMarker",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "ManualChangedAtUtc",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "MarginNote",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "MarginPurchaseValue",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "Notes",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "ProportionPercent",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "ProportionYear",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "ReceivedDate",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "ReduceNetAmount",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "RelatedEntryId",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "SaleDate",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "VatRegisterId",
                schema: "doc",
                table: "VatRegisterEntries");

            migrationBuilder.DropColumn(
                name: "BuyerNetField",
                schema: "ref",
                table: "VatFaMappings");

            migrationBuilder.DropColumn(
                name: "BuyerVatField",
                schema: "ref",
                table: "VatFaMappings");

            migrationBuilder.DropColumn(
                name: "NetSubsetField",
                schema: "ref",
                table: "VatFaMappings");

            migrationBuilder.DropColumn(
                name: "OutsideJpk",
                schema: "ref",
                table: "VatFaMappings");

            migrationBuilder.DropColumn(
                name: "DefaultPurchaseVatRegisterId",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropColumn(
                name: "DefaultSaleVatRegisterId",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropColumn(
                name: "JpkNoKsefMarker",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropColumn(
                name: "JpkProofCode",
                schema: "doc",
                table: "DocumentKinds");

            migrationBuilder.DropColumn(
                name: "JpkMergeEntryParts",
                schema: "core",
                table: "CompanyProfile");

            migrationBuilder.AlterColumn<string>(
                name: "Field",
                schema: "doc",
                table: "VatRegisterAmounts",
                type: "varchar(16)",
                nullable: false,
                collation: "Latin1_General_100_BIN2",
                oldClrType: typeof(string),
                oldType: "varchar(32)",
                oldCollation: "Latin1_General_100_BIN2");
        }
    }
}
