using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class AssetsAdr087 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "asset");

            migrationBuilder.CreateTable(
                name: "Assets",
                schema: "asset",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InventoryNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    ClassSymbol = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: true),
                    IntangibleKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    AcquiredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    AcceptedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    EnteredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    AcquisitionKind = table.Column<string>(type: "varchar(1)", unicode: false, maxLength: 1, nullable: true),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    DocumentNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    KsefNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    AcceptanceNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Place = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Person = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    OwnershipShare = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    CarKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    CarLimit = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Subsidy = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DeductedVat = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    IsNew = table.Column<bool>(type: "bit", nullable: false),
                    IsUsed = table.Column<bool>(type: "bit", nullable: false),
                    Reclassified = table.Column<bool>(type: "bit", nullable: false),
                    CostInLedgerAccepted = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Assets", x => x.Id);
                    table.CheckConstraint("CK_Assets_AcquisitionKind", "[AcquisitionKind] IS NULL OR [AcquisitionKind] IN ('F', 'S', 'D', 'N', 'W', 'I')");
                    table.CheckConstraint("CK_Assets_CarKind", "[CarKind] IS NULL OR [CarKind] IN ('Electric', 'LowEmission', 'Other', 'Rented')");
                    table.CheckConstraint("CK_Assets_IntangibleKind", "[IntangibleKind] IS NULL OR [IntangibleKind] IN ('Licence', 'Development', 'Other')");
                    table.CheckConstraint("CK_Assets_InventoryNumber", "LEN(LTRIM(RTRIM([InventoryNumber]))) > 0");
                    table.CheckConstraint("CK_Assets_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_Assets_OwnershipShare", "[OwnershipShare] > 0 AND [OwnershipShare] <= 100");
                    table.CheckConstraint("CK_Assets_Status", "[Status] IN ('FixedAsset', 'Intangible', 'Equipment')");
                    table.ForeignKey(
                        name: "FK_Assets_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AssetStatements",
                schema: "asset",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Period = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Number = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    InLedger = table.Column<bool>(type: "bit", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Cost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetStatements", x => x.Id);
                    table.CheckConstraint("CK_AssetStatements_Document", "[InLedger] = 1 OR [DocumentId] IS NULL");
                    table.CheckConstraint("CK_AssetStatements_Kind", "[Kind] IN ('Monthly', 'Correction')");
                    table.CheckConstraint("CK_AssetStatements_Period", "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_AssetStatements_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AssetEvents",
                schema: "asset",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AssetId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    FromPeriod = table.Column<int>(type: "int", nullable: false),
                    ToPeriod = table.Column<int>(type: "int", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    ResidualExcluded = table.Column<bool>(type: "bit", nullable: false),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    DocumentNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ReversesEventId = table.Column<int>(type: "int", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorIssuerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetEvents", x => x.Id);
                    table.CheckConstraint("CK_AssetEvents_Kind", "[Kind] IN ('Improvement', 'Detachment', 'Attachment', 'ValueCorrection', 'Suspension', 'Sale', 'Liquidation', 'Theft', 'Shortage', 'PrivateUse', 'Donation', 'Contribution', 'Reversal')");
                    table.CheckConstraint("CK_AssetEvents_Period", "[FromPeriod] / 100 BETWEEN 1900 AND 9999 AND [FromPeriod] % 100 BETWEEN 1 AND 12 AND ([ToPeriod] IS NULL OR [ToPeriod] >= [FromPeriod])");
                    table.CheckConstraint("CK_AssetEvents_Reversal", "([Kind] = 'Reversal' AND [ReversesEventId] IS NOT NULL) OR ([Kind] <> 'Reversal' AND [ReversesEventId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_AssetEvents_AssetEvents_ReversesEventId",
                        column: x => x.ReversesEventId,
                        principalSchema: "asset",
                        principalTable: "AssetEvents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AssetEvents_Assets_AssetId",
                        column: x => x.AssetId,
                        principalSchema: "asset",
                        principalTable: "Assets",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AssetEvents_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AssetMethods",
                schema: "asset",
                columns: table => new
                {
                    FromPeriod = table.Column<int>(type: "int", nullable: false),
                    AssetId = table.Column<int>(type: "int", nullable: false),
                    Method = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: true),
                    Factor = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    Months = table.Column<int>(type: "int", nullable: true),
                    Frequency = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    OneOffLimit = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    OneOffAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    OneOffPeriod = table.Column<int>(type: "int", nullable: true),
                    RestMethod = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    BusinessShare = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    SeasonFrom = table.Column<byte>(type: "tinyint", nullable: true),
                    SeasonTo = table.Column<byte>(type: "tinyint", nullable: true),
                    SeasonFullRate = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetMethods", x => new { x.AssetId, x.FromPeriod });
                    table.CheckConstraint("CK_AssetMethods_BusinessShare", "[BusinessShare] > 0 AND [BusinessShare] <= 100");
                    table.CheckConstraint("CK_AssetMethods_Frequency", "[Frequency] IN ('Monthly', 'Quarterly', 'Yearly')");
                    table.CheckConstraint("CK_AssetMethods_Method", "[Method] IN ('Linear', 'Individual', 'Declining', 'OneOff', 'None')");
                    table.CheckConstraint("CK_AssetMethods_OneOffLimit", "[OneOffLimit] IS NULL OR [OneOffLimit] IN ('LowValue', 'DeMinimis', 'New')");
                    table.CheckConstraint("CK_AssetMethods_Period", "[FromPeriod] / 100 BETWEEN 1900 AND 9999 AND [FromPeriod] % 100 BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_AssetMethods_Assets_AssetId",
                        column: x => x.AssetId,
                        principalSchema: "asset",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssetValueItems",
                schema: "asset",
                columns: table => new
                {
                    Ordinal = table.Column<int>(type: "int", nullable: false),
                    AssetId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    DocumentNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetValueItems", x => new { x.AssetId, x.Ordinal });
                    table.ForeignKey(
                        name: "FK_AssetValueItems_Assets_AssetId",
                        column: x => x.AssetId,
                        principalSchema: "asset",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AssetValueItems_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AssetWriteOffs",
                schema: "asset",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AssetId = table.Column<int>(type: "int", nullable: false),
                    StatementId = table.Column<int>(type: "int", nullable: true),
                    Period = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Cost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    InputJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetWriteOffs", x => x.Id);
                    table.CheckConstraint("CK_AssetWriteOffs_Json", "[InputJson] IS NULL OR ISJSON([InputJson]) = 1");
                    table.CheckConstraint("CK_AssetWriteOffs_Kind", "[Kind] IN ('Regular', 'Opening', 'Correction', 'Residual')");
                    table.CheckConstraint("CK_AssetWriteOffs_Period", "[Period] / 100 BETWEEN 1900 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_AssetWriteOffs_Statement", "([Kind] = 'Opening' AND [StatementId] IS NULL) OR ([Kind] <> 'Opening' AND [StatementId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_AssetWriteOffs_AssetStatements_StatementId",
                        column: x => x.StatementId,
                        principalSchema: "asset",
                        principalTable: "AssetStatements",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AssetWriteOffs_Assets_AssetId",
                        column: x => x.AssetId,
                        principalSchema: "asset",
                        principalTable: "Assets",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssetEvents_AssetId",
                schema: "asset",
                table: "AssetEvents",
                column: "AssetId");

            migrationBuilder.CreateIndex(
                name: "IX_AssetEvents_DocumentId",
                schema: "asset",
                table: "AssetEvents",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_AssetEvents_ReversesEventId",
                schema: "asset",
                table: "AssetEvents",
                column: "ReversesEventId",
                unique: true,
                filter: "[ReversesEventId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Assets_DocumentId",
                schema: "asset",
                table: "Assets",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_Assets_InventoryNumber",
                schema: "asset",
                table: "Assets",
                column: "InventoryNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssetStatements_DocumentId",
                schema: "asset",
                table: "AssetStatements",
                column: "DocumentId",
                unique: true,
                filter: "[DocumentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AssetStatements_Number",
                schema: "asset",
                table: "AssetStatements",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssetStatements_Period",
                schema: "asset",
                table: "AssetStatements",
                column: "Period");

            migrationBuilder.CreateIndex(
                name: "IX_AssetValueItems_DocumentId",
                schema: "asset",
                table: "AssetValueItems",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_AssetWriteOffs_AssetId_Period_Kind",
                schema: "asset",
                table: "AssetWriteOffs",
                columns: new[] { "AssetId", "Period", "Kind" },
                unique: true,
                filter: "[Kind] <> 'Correction'");

            migrationBuilder.CreateIndex(
                name: "IX_AssetWriteOffs_StatementId",
                schema: "asset",
                table: "AssetWriteOffs",
                column: "StatementId");

            // ADR-087 §3.1: zdarzenia i odpisy są niezmienne. Zdarzenie cofa kolejne zdarzenie, a wycofanie zestawienia (do zamknięcia
            // miesiąca) usuwa jego odpisy razem z dokumentem — dlatego wyzwalacz blokuje zmianę, nie usunięcie.
            migrationBuilder.Sql("""
                CREATE TRIGGER asset.TR_AssetEvents_Immutable
                ON asset.AssetEvents AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51087, N'Zdarzenie środka trwałego jest niezmienne.', 1;
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER asset.TR_AssetWriteOffs_Immutable
                ON asset.AssetWriteOffs AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51087, N'Zapisany odpis amortyzacyjny jest niezmienny.', 1;
                END;
                """);

            // ADR-087 §5: kategorie podpowiadane przy odpisach i przy fakturze zakupu środka. Tylko brakujące kody — bez zmiany wpisów firmy.
            migrationBuilder.Sql("""
                DECLARE @now datetimeoffset(7) = SYSDATETIMEOFFSET();
                INSERT INTO [ref].[AccountingCategories] ([Code], [Name], [KpirField], [ResearchCost], [LumpSumRate], [IsActive], [CreatedAtUtc], [UpdatedAtUtc])
                SELECT v.[Code], v.[Name], v.[KpirField], 0, NULL, 1, @now, @now
                FROM (VALUES
                    ('AMORTYZACJA', N'Amortyzacja środków trwałych i wartości niematerialnych', 'OtherExpenses'),
                    ('ZAKUP-ST', N'Zakup środka trwałego (koszt przez amortyzację)', NULL)
                ) AS v ([Code], [Name], [KpirField])
                WHERE NOT EXISTS (SELECT 1 FROM [ref].[AccountingCategories] c WHERE c.[Code] = v.[Code]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Kategorie zostają — mogą być już użyte w dokumentach.
            migrationBuilder.DropTable(
                name: "AssetEvents",
                schema: "asset");

            migrationBuilder.DropTable(
                name: "AssetMethods",
                schema: "asset");

            migrationBuilder.DropTable(
                name: "AssetValueItems",
                schema: "asset");

            migrationBuilder.DropTable(
                name: "AssetWriteOffs",
                schema: "asset");

            migrationBuilder.DropTable(
                name: "AssetStatements",
                schema: "asset");

            migrationBuilder.DropTable(
                name: "Assets",
                schema: "asset");
        }
    }
}
