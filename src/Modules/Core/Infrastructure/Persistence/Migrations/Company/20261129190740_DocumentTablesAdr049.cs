using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Vatowiec.Core.Infrastructure.Persistence.Migrations.Company
{
    /// <inheritdoc />
    public partial class DocumentTablesAdr049 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "doc");

            migrationBuilder.AddColumn<byte>(
                name: "FaPaymentForm",
                schema: "ref",
                table: "PaymentMethods",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EoriNumber",
                schema: "core",
                table: "Contractors",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccountingCategories",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Account = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountingCategories", x => x.Id);
                    table.CheckConstraint("CK_AccountingCategories_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "DocumentDescriptionKinds",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FaField = table.Column<string>(type: "varchar(64)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentDescriptionKinds", x => x.Id);
                    table.CheckConstraint("CK_DocumentDescriptionKinds_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "DocumentPartyRoles",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FaElement = table.Column<string>(type: "varchar(32)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    FaRoleCode = table.Column<byte>(type: "tinyint", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentPartyRoles", x => x.Id);
                    table.CheckConstraint("CK_DocumentPartyRoles_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "DocumentRelationKinds",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentRelationKinds", x => x.Id);
                    table.CheckConstraint("CK_DocumentRelationKinds_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "ExchangeRateKinds",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRateKinds", x => x.Id);
                    table.CheckConstraint("CK_ExchangeRateKinds_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "GtuCodes",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GtuCodes", x => x.Id);
                    table.CheckConstraint("CK_GtuCodes_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "NumberingSeries",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Pattern = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ResetPeriod = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    DateSource = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NumberingSeries", x => x.Id);
                    table.CheckConstraint("CK_NumberingSeries_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                    table.CheckConstraint("CK_NumberingSeries_DateSource", "[DateSource] IS NULL OR [DateSource] IN ('IssueDate','ReceivedDate','SaleDate')");
                    table.CheckConstraint("CK_NumberingSeries_ResetPeriod", "[ResetPeriod] IS NULL OR [ResetPeriod] IN ('None','Year','Month')");
                });

            migrationBuilder.CreateTable(
                name: "ProcedureCodes",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcedureCodes", x => x.Id);
                    table.CheckConstraint("CK_ProcedureCodes_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "VatCategories",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RequiresVatEu = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatCategories", x => x.Id);
                    table.CheckConstraint("CK_VatCategories_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "VatRates",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Rate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatRates", x => x.Id);
                    table.CheckConstraint("CK_VatRates_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "DocumentKinds",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Symbol = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Direction = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    InvoiceKind = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    CorrectionKindId = table.Column<int>(type: "int", nullable: true),
                    NumberingSeriesId = table.Column<int>(type: "int", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentKinds", x => x.Id);
                    table.CheckConstraint("CK_DocumentKinds_Direction", "[Direction] IN ('Sale','Purchase','Internal')");
                    table.CheckConstraint("CK_DocumentKinds_Symbol", "LEN(LTRIM(RTRIM([Symbol]))) > 0");
                    table.ForeignKey(
                        name: "FK_DocumentKinds_DocumentKinds_CorrectionKindId",
                        column: x => x.CorrectionKindId,
                        principalSchema: "doc",
                        principalTable: "DocumentKinds",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentKinds_NumberingSeries_NumberingSeriesId",
                        column: x => x.NumberingSeriesId,
                        principalSchema: "doc",
                        principalTable: "NumberingSeries",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "NumberingCounters",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NumberingSeriesId = table.Column<int>(type: "int", nullable: false),
                    PeriodKey = table.Column<int>(type: "int", nullable: false),
                    LastNumber = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NumberingCounters", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NumberingCounters_NumberingSeries_NumberingSeriesId",
                        column: x => x.NumberingSeriesId,
                        principalSchema: "doc",
                        principalTable: "NumberingSeries",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ProductGroups",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ParentId = table.Column<int>(type: "int", nullable: true),
                    VatRateId = table.Column<int>(type: "int", nullable: true),
                    VatCategoryId = table.Column<int>(type: "int", nullable: true),
                    AccountingCategoryId = table.Column<int>(type: "int", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    GtuCodeId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductGroups", x => x.Id);
                    table.CheckConstraint("CK_ProductGroups_Code", "LEN(LTRIM(RTRIM([Code]))) > 0");
                    table.CheckConstraint("CK_ProductGroups_Parent", "[ParentId] IS NULL OR [ParentId] <> [Id]");
                    table.ForeignKey(
                        name: "FK_ProductGroups_AccountingCategories_AccountingCategoryId",
                        column: x => x.AccountingCategoryId,
                        principalSchema: "ref",
                        principalTable: "AccountingCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProductGroups_GtuCodes_GtuCodeId",
                        column: x => x.GtuCodeId,
                        principalSchema: "ref",
                        principalTable: "GtuCodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProductGroups_ProductGroups_ParentId",
                        column: x => x.ParentId,
                        principalSchema: "core",
                        principalTable: "ProductGroups",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProductGroups_VatCategories_VatCategoryId",
                        column: x => x.VatCategoryId,
                        principalSchema: "ref",
                        principalTable: "VatCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProductGroups_VatRates_VatRateId",
                        column: x => x.VatRateId,
                        principalSchema: "ref",
                        principalTable: "VatRates",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VatFaMappings",
                schema: "ref",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VatCategoryId = table.Column<int>(type: "int", nullable: false),
                    VatRateId = table.Column<int>(type: "int", nullable: true),
                    SchemaVersion = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    NetField = table.Column<string>(type: "varchar(32)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    VatField = table.Column<string>(type: "varchar(32)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    VatPlnField = table.Column<string>(type: "varchar(32)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    LineRateCode = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    AnnotationField = table.Column<string>(type: "varchar(32)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VatFaMappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VatFaMappings_VatCategories_VatCategoryId",
                        column: x => x.VatCategoryId,
                        principalSchema: "ref",
                        principalTable: "VatCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_VatFaMappings_VatRates_VatRateId",
                        column: x => x.VatRateId,
                        principalSchema: "ref",
                        principalTable: "VatRates",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Documents",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    KsefNumber = table.Column<string>(type: "varchar(36)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    DocumentKindId = table.Column<int>(type: "int", nullable: false),
                    CurrencyCode = table.Column<string>(type: "char(3)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    AuthorContractorId = table.Column<int>(type: "int", nullable: true),
                    IssueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    IssuePlace = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Number = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    SaleDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: true),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    KsefAssignedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: true),
                    ReceivedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    NumberNormalized = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, computedColumnSql: "CAST(UPPER(REPLACE([Number], N' ', N'')) AS nvarchar(256))", stored: true),
                    Description = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    InternalNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Documents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Documents_Contractors_AuthorContractorId",
                        column: x => x.AuthorContractorId,
                        principalSchema: "core",
                        principalTable: "Contractors",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Documents_Currencies_CurrencyCode",
                        column: x => x.CurrencyCode,
                        principalSchema: "ref",
                        principalTable: "Currencies",
                        principalColumn: "Code");
                    table.ForeignKey(
                        name: "FK_Documents_DocumentKinds_DocumentKindId",
                        column: x => x.DocumentKindId,
                        principalSchema: "doc",
                        principalTable: "DocumentKinds",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Products",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    ProductGroupId = table.Column<int>(type: "int", nullable: true),
                    ProductType = table.Column<string>(type: "varchar(16)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    Unit = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    VatRateId = table.Column<int>(type: "int", nullable: true),
                    VatCategoryId = table.Column<int>(type: "int", nullable: true),
                    AccountingCategoryId = table.Column<int>(type: "int", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Gtin = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Pkwiu = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Cn = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Pkob = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    GtuCodeId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Products", x => x.Id);
                    table.CheckConstraint("CK_Products_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_Products_ProductType", "[ProductType] IS NULL OR [ProductType] IN ('Goods','Service')");
                    table.ForeignKey(
                        name: "FK_Products_AccountingCategories_AccountingCategoryId",
                        column: x => x.AccountingCategoryId,
                        principalSchema: "ref",
                        principalTable: "AccountingCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Products_GtuCodes_GtuCodeId",
                        column: x => x.GtuCodeId,
                        principalSchema: "ref",
                        principalTable: "GtuCodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Products_ProductGroups_ProductGroupId",
                        column: x => x.ProductGroupId,
                        principalSchema: "core",
                        principalTable: "ProductGroups",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Products_VatCategories_VatCategoryId",
                        column: x => x.VatCategoryId,
                        principalSchema: "ref",
                        principalTable: "VatCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Products_VatRates_VatRateId",
                        column: x => x.VatRateId,
                        principalSchema: "ref",
                        principalTable: "VatRates",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentBankAccounts",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    ContractorBankAccountId = table.Column<int>(type: "int", nullable: false),
                    IsFactorAccount = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentBankAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentBankAccounts_ContractorBankAccounts_ContractorBankAccountId",
                        column: x => x.ContractorBankAccountId,
                        principalSchema: "core",
                        principalTable: "ContractorBankAccounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentBankAccounts_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentParties",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    PartyRoleId = table.Column<int>(type: "int", nullable: false),
                    ContractorId = table.Column<int>(type: "int", nullable: false),
                    Share = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentParties", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentParties_Contractors_ContractorId",
                        column: x => x.ContractorId,
                        principalSchema: "core",
                        principalTable: "Contractors",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentParties_DocumentPartyRoles_PartyRoleId",
                        column: x => x.PartyRoleId,
                        principalSchema: "doc",
                        principalTable: "DocumentPartyRoles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentParties_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentPayments",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    PaymentKind = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Date = table.Column<DateOnly>(type: "date", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    PaymentMethodCode = table.Column<string>(type: "varchar(32)", nullable: true),
                    TermCount = table.Column<int>(type: "int", nullable: true),
                    TermUnit = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    TermEvent = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentPayments", x => x.Id);
                    table.UniqueConstraint("AK_DocumentPayments_DocumentId_Id", x => new { x.DocumentId, x.Id });
                    table.CheckConstraint("CK_DocumentPayments_Kind", "[PaymentKind] IN ('DUE','METHOD','PAID','ADVANCE')");
                    table.ForeignKey(
                        name: "FK_DocumentPayments_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentPayments_PaymentMethods_PaymentMethodCode",
                        column: x => x.PaymentMethodCode,
                        principalSchema: "ref",
                        principalTable: "PaymentMethods",
                        principalColumn: "Code");
                });

            migrationBuilder.CreateTable(
                name: "DocumentRelations",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    RelatedDocumentId = table.Column<int>(type: "int", nullable: true),
                    RelationKindId = table.Column<int>(type: "int", nullable: false),
                    RelatedNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RelatedIssueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    RelatedKsefNumber = table.Column<string>(type: "varchar(36)", nullable: true, collation: "Latin1_General_100_BIN2"),
                    CorrectionReason = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CorrectionEffect = table.Column<byte>(type: "tinyint", nullable: true),
                    CorrectedPeriod = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CorrectedNumberFixed = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    TotalAmountBeforeCorrection = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentRelations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentRelations_DocumentRelationKinds_RelationKindId",
                        column: x => x.RelationKindId,
                        principalSchema: "doc",
                        principalTable: "DocumentRelationKinds",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentRelations_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentRelations_Documents_RelatedDocumentId",
                        column: x => x.RelatedDocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentSettlements",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    SettlementKind = table.Column<string>(type: "varchar(16)", nullable: false, collation: "Latin1_General_100_BIN2"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentSettlements", x => x.Id);
                    table.CheckConstraint("CK_DocumentSettlements_Kind", "[SettlementKind] IN ('CHARGE','DEDUCTION','CHARGE_SUM','DEDUCTION_SUM','TO_PAY','TO_SETTLE')");
                    table.ForeignKey(
                        name: "FK_DocumentSettlements_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentVatSummaries",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    VatCategoryId = table.Column<int>(type: "int", nullable: false),
                    VatRateId = table.Column<int>(type: "int", nullable: true),
                    NetAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    VatAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    VatAmountPLN = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentVatSummaries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentVatSummaries_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentVatSummaries_VatCategories_VatCategoryId",
                        column: x => x.VatCategoryId,
                        principalSchema: "ref",
                        principalTable: "VatCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentVatSummaries_VatRates_VatRateId",
                        column: x => x.VatRateId,
                        principalSchema: "ref",
                        principalTable: "VatRates",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentLines",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: true),
                    ProductId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    Unit = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(22,6)", precision: 22, scale: 6, nullable: true),
                    UnitPriceNet = table.Column<decimal>(type: "decimal(22,8)", precision: 22, scale: 8, nullable: true),
                    UnitPriceGross = table.Column<decimal>(type: "decimal(22,8)", precision: 22, scale: 8, nullable: true),
                    VatCategoryId = table.Column<int>(type: "int", nullable: true),
                    VatRateId = table.Column<int>(type: "int", nullable: true),
                    AccountingCategoryId = table.Column<int>(type: "int", nullable: true),
                    NetAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    VatAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    GrossAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    LineUid = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    LineSaleDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ProductIndex = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Gtin = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Pkwiu = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Cn = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Pkob = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Discount = table.Column<decimal>(type: "decimal(22,8)", precision: 22, scale: 8, nullable: true),
                    OssVatRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    Annex15 = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    ExciseAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    GtuCodeId = table.Column<int>(type: "int", nullable: true),
                    ProcedureCodeId = table.Column<int>(type: "int", nullable: true),
                    IsBeforeCorrection = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentLines", x => x.Id);
                    table.UniqueConstraint("AK_DocumentLines_DocumentId_Id", x => new { x.DocumentId, x.Id });
                    table.ForeignKey(
                        name: "FK_DocumentLines_AccountingCategories_AccountingCategoryId",
                        column: x => x.AccountingCategoryId,
                        principalSchema: "ref",
                        principalTable: "AccountingCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentLines_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentLines_GtuCodes_GtuCodeId",
                        column: x => x.GtuCodeId,
                        principalSchema: "ref",
                        principalTable: "GtuCodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentLines_ProcedureCodes_ProcedureCodeId",
                        column: x => x.ProcedureCodeId,
                        principalSchema: "ref",
                        principalTable: "ProcedureCodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "core",
                        principalTable: "Products",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentLines_VatCategories_VatCategoryId",
                        column: x => x.VatCategoryId,
                        principalSchema: "ref",
                        principalTable: "VatCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentLines_VatRates_VatRateId",
                        column: x => x.VatRateId,
                        principalSchema: "ref",
                        principalTable: "VatRates",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentDescriptions",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    DocumentLineId = table.Column<int>(type: "int", nullable: true),
                    DescriptionKindId = table.Column<int>(type: "int", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Value = table.Column<string>(type: "nvarchar(3500)", maxLength: 3500, nullable: true),
                    ReferenceDate = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentDescriptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentDescriptions_DocumentDescriptionKinds_DescriptionKindId",
                        column: x => x.DescriptionKindId,
                        principalSchema: "ref",
                        principalTable: "DocumentDescriptionKinds",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentDescriptions_DocumentLines_DocumentId_DocumentLineId",
                        columns: x => new { x.DocumentId, x.DocumentLineId },
                        principalSchema: "doc",
                        principalTable: "DocumentLines",
                        principalColumns: new[] { "DocumentId", "Id" });
                    table.ForeignKey(
                        name: "FK_DocumentDescriptions_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentExchangeRates",
                schema: "doc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    ExchangeRateKindId = table.Column<int>(type: "int", nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(22,6)", precision: 22, scale: 6, nullable: true),
                    DocumentLineId = table.Column<int>(type: "int", nullable: true),
                    DocumentPaymentId = table.Column<int>(type: "int", nullable: true),
                    RateDate = table.Column<DateOnly>(type: "date", nullable: true),
                    RateTable = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentExchangeRates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentExchangeRates_DocumentLines_DocumentId_DocumentLineId",
                        columns: x => new { x.DocumentId, x.DocumentLineId },
                        principalSchema: "doc",
                        principalTable: "DocumentLines",
                        principalColumns: new[] { "DocumentId", "Id" });
                    table.ForeignKey(
                        name: "FK_DocumentExchangeRates_DocumentPayments_DocumentId_DocumentPaymentId",
                        columns: x => new { x.DocumentId, x.DocumentPaymentId },
                        principalSchema: "doc",
                        principalTable: "DocumentPayments",
                        principalColumns: new[] { "DocumentId", "Id" });
                    table.ForeignKey(
                        name: "FK_DocumentExchangeRates_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "doc",
                        principalTable: "Documents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DocumentExchangeRates_ExchangeRateKinds_ExchangeRateKindId",
                        column: x => x.ExchangeRateKindId,
                        principalSchema: "ref",
                        principalTable: "ExchangeRateKinds",
                        principalColumn: "Id");
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "DocumentDescriptionKinds",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "FaField", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, "DESC", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "DodatkowyOpis", true, "Dodatkowy opis", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, "WZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WZ", true, "Numer WZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, "ORDER", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WarunkiTransakcji/Zamowienia", true, "Numer zamówienia", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, "CONTRACT", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WarunkiTransakcji/Umowy", true, "Numer umowy", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, "BATCH", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WarunkiTransakcji/NrPartiiTowaru", true, "Numer partii towaru", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 6, "INCOTERMS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WarunkiTransakcji/WarunkiDostawy", true, "Warunki dostawy", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 7, "FOOTER", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Stopka/Informacje", true, "Informacja w stopce", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 8, "EXRATE", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WarunkiTransakcji/KursUmowny", true, "Kurs umowny", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 9, "CURRENCY", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WarunkiTransakcji/WalutaUmowna", true, "Waluta umowna", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 10, "TRANSPORT", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WarunkiTransakcji/Transport", true, "Informacje o transporcie", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 11, "NST", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/NoweSrodkiTransportu", true, "Nowe środki transportu", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 12, "CASH", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/P_16", true, "Metoda kasowa", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 13, "SELFBILL", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/P_17", true, "Samofakturowanie", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 14, "SPLITPAY", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/P_18A", true, "Mechanizm podzielonej płatności", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 15, "TRIANGULAR", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/P_23", true, "Procedura uproszczona – drugi podatnik", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 16, "NST_42_5", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/NoweSrodkiTransportu/P_42_5", true, "Obowiązek z art. 42 ust. 5", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 17, "EXEMPT_ACT", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/Zwolnienie/P_19A", true, "Podstawa zwolnienia – przepis ustawy", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 18, "EXEMPT_DIR", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/Zwolnienie/P_19B", true, "Podstawa zwolnienia – przepis dyrektywy", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 19, "EXEMPT_OTHER", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Adnotacje/Zwolnienie/P_19C", true, "Podstawa zwolnienia – inna", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 20, "FP", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "FP", true, "Faktura do paragonu (art. 109 ust. 3d)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 21, "TP", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TP", true, "Powiązania między nabywcą a dostawcą", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 22, "EXCISE_REFUND", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "ZwrotAkcyzy", true, "Zwrot akcyzy", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 23, "INTERMEDIARY", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "WarunkiTransakcji/PodmiotPosredniczacy", true, "Podmiot pośredniczący", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 24, "REGISTRY", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Stopka/Rejestry", true, "Numery w rejestrach", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 25, "SKONTO", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Platnosc/Skonto", true, "Skonto", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 26, "PAYLINK", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Platnosc/LinkDoPlatnosci", true, "Link do płatności", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 27, "IPKSEF", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Platnosc/IPKSeF", true, "Identyfikator płatności KSeF", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "doc",
                table: "DocumentKinds",
                columns: new[] { "Id", "CorrectionKindId", "CreatedAtUtc", "Direction", "InvoiceKind", "IsActive", "Name", "NumberingSeriesId", "Symbol", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 2, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", "KOR", true, "Korekta faktury sprzedaży", null, "FKS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", "KOR_ZAL", true, "Korekta faktury zaliczkowej sprzedaży", null, "FKZS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 6, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", "KOR_ROZ", true, "Korekta faktury rozliczeniowej sprzedaży", null, "FKRS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 7, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", "UPR", true, "Faktura uproszczona sprzedaży", null, "FUS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 9, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", "KOR", true, "Korekta faktury zakupu", null, "FKZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 11, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", "KOR_ZAL", true, "Korekta faktury zaliczkowej zakupu", null, "FKZZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 13, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", "KOR_ROZ", true, "Korekta faktury rozliczeniowej zakupu", null, "FKRZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 14, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", "UPR", true, "Faktura uproszczona zakupu", null, "FUZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 15, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", null, true, "Rachunek sprzedaży", null, "RS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 16, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", null, true, "Rachunek zakupu", null, "RZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 17, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", null, true, "Raport fiskalny", null, "RF", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 18, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Internal", null, true, "Dowód wewnętrzny", null, "DW", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 19, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", null, true, "Nota obciążeniowa wystawiona", null, "NKO", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 20, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", null, true, "Nota obciążeniowa otrzymana", null, "NKR", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 21, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Internal", null, true, "Wyciąg bankowy", null, "WB", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 22, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Internal", null, true, "Lista płac", null, "LP", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 23, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", null, true, "Polisa ubezpieczeniowa", null, "POL", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 24, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Internal", null, true, "Polecenie księgowania", null, "PK", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 25, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", null, true, "Dokument celny", null, "SAD", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 27, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", null, true, "Korekta faktury VAT RR", null, "FKRR", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 28, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", null, true, "Zamówienie sprzedaży", null, "ZS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 29, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", null, true, "Zamówienie zakupu", null, "ZZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "doc",
                table: "DocumentPartyRoles",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "FaElement", "FaRoleCode", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, "Seller", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot1", null, true, "Sprzedawca", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, "Buyer", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot2", null, true, "Nabywca", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, "Factor", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)1, true, "Faktor", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, "Recipient", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)2, true, "Odbiorca", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, "OriginalEntity", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)3, true, "Podmiot pierwotny", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 6, "AdditionalBuyer", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)4, true, "Dodatkowy nabywca", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 7, "InvoiceIssuer", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)5, true, "Wystawca faktury", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 8, "Payer", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)6, true, "Dokonujący płatności", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 9, "JstIssuer", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)7, true, "JST – wystawca", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 10, "JstRecipient", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)8, true, "JST – odbiorca", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 11, "VatGroupIssuer", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)9, true, "Członek GV – wystawca", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 12, "VatGroupRecipient", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)10, true, "Członek GV – odbiorca", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 13, "Employee", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot3", (byte)11, true, "Pracownik", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 14, "EnforcementAuthority", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PodmiotUpowazniony", (byte)1, true, "Organ egzekucyjny", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 15, "Bailiff", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PodmiotUpowazniony", (byte)2, true, "Komornik", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 16, "TaxRepresentative", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PodmiotUpowazniony", (byte)3, true, "Przedstawiciel podatkowy", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 17, "OriginalSeller", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot1K", null, true, "Sprzedawca przed korektą", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 18, "OriginalBuyer", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Podmiot2K", null, true, "Nabywca przed korektą", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "doc",
                table: "DocumentRelationKinds",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, "COR", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Korekta dokumentu", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, "ADV", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Rozliczenie zaliczki", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, "PAY", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dokument zapłaty", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, "ORD", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Zamówienie lub umowa", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "ExchangeRateKinds",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, "ADVANCE", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Kurs dla faktury zaliczkowej", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, "BEFORE_CORRECTION", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Kurs przed korektą", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, "ADVANCE_PAYMENT", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Kurs zapłaty przed fakturą zaliczkową", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, "LINE", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Kurs dla pozycji", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, "DOCUMENT", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Kurs dla całego dokumentu", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "GtuCodes",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, "GTU_01", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. a rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, "GTU_02", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. b rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, "GTU_03", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. c rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, "GTU_04", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. d rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, "GTU_05", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. e rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 6, "GTU_06", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. f rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 7, "GTU_07", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. g rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 8, "GTU_08", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. h rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 9, "GTU_09", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. i rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 10, "GTU_10", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. j rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 11, "GTU_11", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Świadczenie usług, o których mowa w § 10 ust. 3 pkt 2 lit. a rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 12, "GTU_12", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Świadczenie usług, o których mowa w § 10 ust. 3 pkt 2 lit. b rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 13, "GTU_13", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Świadczenie usług, o których mowa w § 10 ust. 3 pkt 2 lit. c rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.UpdateData(
                schema: "ref",
                table: "PaymentMethods",
                keyColumn: "Id",
                keyValue: 1,
                column: "FaPaymentForm",
                value: (byte)6);

            migrationBuilder.UpdateData(
                schema: "ref",
                table: "PaymentMethods",
                keyColumn: "Id",
                keyValue: 2,
                column: "FaPaymentForm",
                value: (byte)1);

            migrationBuilder.UpdateData(
                schema: "ref",
                table: "PaymentMethods",
                keyColumn: "Id",
                keyValue: 3,
                column: "FaPaymentForm",
                value: (byte)2);

            migrationBuilder.UpdateData(
                schema: "ref",
                table: "PaymentMethods",
                keyColumn: "Id",
                keyValue: 4,
                column: "FaPaymentForm",
                value: null);

            migrationBuilder.UpdateData(
                schema: "ref",
                table: "PaymentMethods",
                keyColumn: "Id",
                keyValue: 5,
                column: "FaPaymentForm",
                value: null);

            migrationBuilder.InsertData(
                schema: "ref",
                table: "ProcedureCodes",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, "WSTO_EE", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 2a rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, "IED", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 2b rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, "TT_D", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 5 rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, "I_42", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 8 rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, "I_63", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 9 rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 6, "B_SPV", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 10 rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 7, "B_SPV_DOSTAWA", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 11 rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 8, "B_MPV_PROWIZJA", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 12 rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "VatCategories",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[] { 1, "KR", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Transakcja krajowa", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "VatCategories",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "RequiresVatEu", "UpdatedAtUtc" },
                values: new object[] { 2, "WDT", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Wewnątrzwspólnotowa dostawa towarów", true, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "VatCategories",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 3, "WNT", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Wewnątrzwspólnotowe nabycie towarów", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, "EX", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Eksport towarów", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, "IM", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Import towarów", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "VatCategories",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "RequiresVatEu", "UpdatedAtUtc" },
                values: new object[] { 6, "EU_SERV", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Świadczenie usług – art. 100 ust. 1 pkt 4", true, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "VatCategories",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 7, "IM_SERV", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Import usług", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 8, "OUTSIDE", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Dostawa lub świadczenie usług poza terytorium kraju – pozostałe", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 9, "OSS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Procedura unijna OSS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 10, "TAXI", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Ryczałt dla taksówek osobowych", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 11, "RC", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Krajowe odwrotne obciążenie", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 12, "MARGIN_TOUR", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Procedura marży – usługi turystyki", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 13, "MARGIN_USED", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Procedura marży – towary używane", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 14, "MARGIN_ART", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Procedura marży – dzieła sztuki", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 15, "MARGIN_ANTIQ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Procedura marży – przedmioty kolekcjonerskie i antyki", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "VatRates",
                columns: new[] { "Id", "Code", "CreatedAtUtc", "IsActive", "Name", "Rate", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, "23", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "23%", 23m, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, "22", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "22%", 22m, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, "8", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "8%", 8m, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, "7", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "7%", 7m, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, "5", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "5%", 5m, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 6, "4", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "4% (ryczałt dla taksówek)", 4m, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 7, "0", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "0%", 0m, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 8, "ZW", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Zwolniony", null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 9, "NP", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Nie podlega", null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 10, "OO", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Odwrotne obciążenie", null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "doc",
                table: "DocumentKinds",
                columns: new[] { "Id", "CorrectionKindId", "CreatedAtUtc", "Direction", "InvoiceKind", "IsActive", "Name", "NumberingSeriesId", "Symbol", "UpdatedAtUtc" },
                values: new object[,]
                {
                    { 1, 2, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", "VAT", true, "Faktura sprzedaży", null, "FS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, 4, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", "ZAL", true, "Faktura zaliczkowa sprzedaży", null, "FZS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, 6, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sale", "ROZ", true, "Faktura rozliczeniowa sprzedaży", null, "FRS", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 8, 9, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", "VAT", true, "Faktura zakupu", null, "FZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 10, 11, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", "ZAL", true, "Faktura zaliczkowa zakupu", null, "FZZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 12, 13, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", "ROZ", true, "Faktura rozliczeniowa zakupu", null, "FRZ", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 26, 27, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Purchase", null, true, "Faktura VAT RR", null, "FRR", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "ref",
                table: "VatFaMappings",
                columns: new[] { "Id", "AnnotationField", "CreatedAtUtc", "LineRateCode", "NetField", "SchemaVersion", "UpdatedAtUtc", "VatCategoryId", "VatField", "VatPlnField", "VatRateId" },
                values: new object[,]
                {
                    { 1, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "23", "P_13_1", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 1, "P_14_1", "P_14_1W", 1 },
                    { 2, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "22", "P_13_1", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 1, "P_14_1", "P_14_1W", 2 },
                    { 3, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "8", "P_13_2", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 1, "P_14_2", "P_14_2W", 3 },
                    { 4, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "7", "P_13_2", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 1, "P_14_2", "P_14_2W", 4 },
                    { 5, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "5", "P_13_3", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 1, "P_14_3", "P_14_3W", 5 },
                    { 6, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "0 KR", "P_13_6_1", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 1, null, null, 7 },
                    { 7, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "0 WDT", "P_13_6_2", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 2, null, null, 7 },
                    { 8, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "0 EX", "P_13_6_3", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 4, null, null, 7 },
                    { 9, "P_19", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "zw", "P_13_7", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 1, null, null, 8 },
                    { 10, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "np I", "P_13_8", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 8, null, null, 9 },
                    { 11, "P_18", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "np II", "P_13_9", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 6, null, null, 9 },
                    { 12, "P_18", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "oo", "P_13_10", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 11, null, null, 10 },
                    { 13, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "4", "P_13_4", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 10, "P_14_4", "P_14_4W", 6 },
                    { 14, null, new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "P_13_5", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 9, "P_14_5", null, null },
                    { 15, "P_PMarzy_2", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "P_13_11", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 12, null, null, null },
                    { 16, "P_PMarzy_3_1", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "P_13_11", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 13, null, null, null },
                    { 17, "P_PMarzy_3_2", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "P_13_11", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 14, null, null, null },
                    { 18, "P_PMarzy_3_3", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "P_13_11", "FA(3)", new DateTimeOffset(new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 15, null, null, null }
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Contractors_OwnCompanyActive",
                schema: "core",
                table: "Contractors",
                sql: "[Id] <> 0 OR [IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_AccountingCategories_Code",
                schema: "ref",
                table: "AccountingCategories",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentBankAccounts_ContractorBankAccountId",
                schema: "doc",
                table: "DocumentBankAccounts",
                column: "ContractorBankAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentBankAccounts_DocumentId",
                schema: "doc",
                table: "DocumentBankAccounts",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentDescriptionKinds_Code",
                schema: "ref",
                table: "DocumentDescriptionKinds",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentDescriptions_DescriptionKindId",
                schema: "doc",
                table: "DocumentDescriptions",
                column: "DescriptionKindId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentDescriptions_DocumentId_DocumentLineId",
                schema: "doc",
                table: "DocumentDescriptions",
                columns: new[] { "DocumentId", "DocumentLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExchangeRates_DocumentId_DocumentLineId",
                schema: "doc",
                table: "DocumentExchangeRates",
                columns: new[] { "DocumentId", "DocumentLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExchangeRates_DocumentId_DocumentPaymentId",
                schema: "doc",
                table: "DocumentExchangeRates",
                columns: new[] { "DocumentId", "DocumentPaymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentExchangeRates_ExchangeRateKindId",
                schema: "doc",
                table: "DocumentExchangeRates",
                column: "ExchangeRateKindId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentKinds_CorrectionKindId",
                schema: "doc",
                table: "DocumentKinds",
                column: "CorrectionKindId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentKinds_NumberingSeriesId",
                schema: "doc",
                table: "DocumentKinds",
                column: "NumberingSeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentKinds_Symbol",
                schema: "doc",
                table: "DocumentKinds",
                column: "Symbol",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLines_AccountingCategoryId",
                schema: "doc",
                table: "DocumentLines",
                column: "AccountingCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLines_GtuCodeId",
                schema: "doc",
                table: "DocumentLines",
                column: "GtuCodeId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLines_ProcedureCodeId",
                schema: "doc",
                table: "DocumentLines",
                column: "ProcedureCodeId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLines_ProductId",
                schema: "doc",
                table: "DocumentLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLines_VatCategoryId",
                schema: "doc",
                table: "DocumentLines",
                column: "VatCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentLines_VatRateId",
                schema: "doc",
                table: "DocumentLines",
                column: "VatRateId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentParties_ContractorId",
                schema: "doc",
                table: "DocumentParties",
                column: "ContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentParties_DocumentId",
                schema: "doc",
                table: "DocumentParties",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentParties_PartyRoleId",
                schema: "doc",
                table: "DocumentParties",
                column: "PartyRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentPartyRoles_Code",
                schema: "doc",
                table: "DocumentPartyRoles",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentPayments_PaymentMethodCode",
                schema: "doc",
                table: "DocumentPayments",
                column: "PaymentMethodCode");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentRelationKinds_Code",
                schema: "doc",
                table: "DocumentRelationKinds",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentRelations_DocumentId",
                schema: "doc",
                table: "DocumentRelations",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentRelations_RelatedDocumentId",
                schema: "doc",
                table: "DocumentRelations",
                column: "RelatedDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentRelations_RelationKindId",
                schema: "doc",
                table: "DocumentRelations",
                column: "RelationKindId");

            migrationBuilder.CreateIndex(
                name: "IX_Documents_AuthorContractorId_NumberNormalized",
                schema: "doc",
                table: "Documents",
                columns: new[] { "AuthorContractorId", "NumberNormalized" });

            migrationBuilder.CreateIndex(
                name: "IX_Documents_CurrencyCode",
                schema: "doc",
                table: "Documents",
                column: "CurrencyCode");

            migrationBuilder.CreateIndex(
                name: "IX_Documents_DocumentKindId_IssueDate_Id",
                schema: "doc",
                table: "Documents",
                columns: new[] { "DocumentKindId", "IssueDate", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Documents_InternalNumber",
                schema: "doc",
                table: "Documents",
                column: "InternalNumber");

            migrationBuilder.CreateIndex(
                name: "IX_Documents_KsefNumber",
                schema: "doc",
                table: "Documents",
                column: "KsefNumber",
                unique: true,
                filter: "[KsefNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentSettlements_DocumentId",
                schema: "doc",
                table: "DocumentSettlements",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentVatSummaries_DocumentId",
                schema: "doc",
                table: "DocumentVatSummaries",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentVatSummaries_VatCategoryId",
                schema: "doc",
                table: "DocumentVatSummaries",
                column: "VatCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentVatSummaries_VatRateId",
                schema: "doc",
                table: "DocumentVatSummaries",
                column: "VatRateId");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRateKinds_Code",
                schema: "ref",
                table: "ExchangeRateKinds",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GtuCodes_Code",
                schema: "ref",
                table: "GtuCodes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NumberingCounters_NumberingSeriesId_PeriodKey",
                schema: "doc",
                table: "NumberingCounters",
                columns: new[] { "NumberingSeriesId", "PeriodKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NumberingSeries_Code",
                schema: "doc",
                table: "NumberingSeries",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProcedureCodes_Code",
                schema: "ref",
                table: "ProcedureCodes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductGroups_AccountingCategoryId",
                schema: "core",
                table: "ProductGroups",
                column: "AccountingCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductGroups_Code",
                schema: "core",
                table: "ProductGroups",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductGroups_GtuCodeId",
                schema: "core",
                table: "ProductGroups",
                column: "GtuCodeId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductGroups_ParentId",
                schema: "core",
                table: "ProductGroups",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductGroups_VatCategoryId",
                schema: "core",
                table: "ProductGroups",
                column: "VatCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductGroups_VatRateId",
                schema: "core",
                table: "ProductGroups",
                column: "VatRateId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_AccountingCategoryId",
                schema: "core",
                table: "Products",
                column: "AccountingCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_Code",
                schema: "core",
                table: "Products",
                column: "Code");

            migrationBuilder.CreateIndex(
                name: "IX_Products_GtuCodeId",
                schema: "core",
                table: "Products",
                column: "GtuCodeId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_ProductGroupId",
                schema: "core",
                table: "Products",
                column: "ProductGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_VatCategoryId",
                schema: "core",
                table: "Products",
                column: "VatCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_VatRateId",
                schema: "core",
                table: "Products",
                column: "VatRateId");

            migrationBuilder.CreateIndex(
                name: "IX_VatCategories_Code",
                schema: "ref",
                table: "VatCategories",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VatFaMappings_VatCategoryId_VatRateId_SchemaVersion",
                schema: "ref",
                table: "VatFaMappings",
                columns: new[] { "VatCategoryId", "VatRateId", "SchemaVersion" },
                unique: true,
                filter: "[VatRateId] IS NOT NULL AND [SchemaVersion] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VatFaMappings_VatRateId",
                schema: "ref",
                table: "VatFaMappings",
                column: "VatRateId");

            migrationBuilder.CreateIndex(
                name: "IX_VatRates_Code",
                schema: "ref",
                table: "VatRates",
                column: "Code",
                unique: true);

            // ADR-049: brakujące formy płatności FA(3). Bez jawnych Id i tylko gdy kodu jeszcze
            // nie ma, bo użytkownik mógł już dopisać własne formy (Id z IDENTITY).
            migrationBuilder.Sql("""
                INSERT INTO ref.PaymentMethods (Code, Name, IsActive, FaPaymentForm, CreatedAtUtc, UpdatedAtUtc)
                SELECT v.Code, v.Name, 1, v.Form, SYSUTCDATETIME(), SYSUTCDATETIME()
                FROM (VALUES ('BON', N'Bon', CAST(3 AS tinyint)), ('CHECK', N'Czek', CAST(4 AS tinyint)),
                             ('CREDIT', N'Kredyt', CAST(5 AS tinyint)), ('MOBILE', N'Płatność mobilna', CAST(7 AS tinyint))) AS v(Code, Name, Form)
                WHERE NOT EXISTS (SELECT 1 FROM ref.PaymentMethods p WHERE p.Code = v.Code);
                """);

            // ADR-049/050: Twoja firma jako kontrahent o Id 0. Dane początkowe z profilu firmy,
            // jeśli już jest (istniejące bazy); w nowej bazie nazwę ustawia provisioning.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM core.Contractors WHERE Id = 0)
                BEGIN
                    DECLARE @name nvarchar(256) = COALESCE((SELECT TOP (1) [Name] FROM core.CompanyProfile), N'Moja firma');
                    DECLARE @nip nvarchar(100) = (SELECT TOP (1) Nip FROM core.CompanyProfile);
                    DECLARE @regon nvarchar(100) = (SELECT TOP (1) Regon FROM core.CompanyProfile);
                    DECLARE @code nvarchar(64) = N'FIRMA';
                    IF EXISTS (SELECT 1 FROM core.Contractors WHERE Code = @code) SET @code = N'FIRMA-0';
                    SET IDENTITY_INSERT core.Contractors ON;
                    INSERT INTO core.Contractors (Id, Code, [Name], CountryCode, TaxId, Regon, IsActive, CreatedAtUtc, UpdatedAtUtc)
                    VALUES (0, @code, @name, 'PL', @nip, @regon, 1, SYSUTCDATETIME(), SYSUTCDATETIME());
                    SET IDENTITY_INSERT core.Contractors OFF;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rekord firmy (Id 0) i dopisane formy płatności zostają: mogą być już używane
            // w kartotece. Cofnięcie usuwa tabele dokumentów, słowniki i nowe kolumny.
            migrationBuilder.DropTable(
                name: "DocumentBankAccounts",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "DocumentDescriptions",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "DocumentExchangeRates",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "DocumentParties",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "DocumentRelations",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "DocumentSettlements",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "DocumentVatSummaries",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "NumberingCounters",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "VatFaMappings",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "DocumentDescriptionKinds",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "DocumentLines",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "DocumentPayments",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "ExchangeRateKinds",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "DocumentPartyRoles",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "DocumentRelationKinds",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "ProcedureCodes",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "Products",
                schema: "core");

            migrationBuilder.DropTable(
                name: "Documents",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "ProductGroups",
                schema: "core");

            migrationBuilder.DropTable(
                name: "DocumentKinds",
                schema: "doc");

            migrationBuilder.DropTable(
                name: "AccountingCategories",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "GtuCodes",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "VatCategories",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "VatRates",
                schema: "ref");

            migrationBuilder.DropTable(
                name: "NumberingSeries",
                schema: "doc");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Contractors_OwnCompanyActive",
                schema: "core",
                table: "Contractors");

            migrationBuilder.DropColumn(
                name: "FaPaymentForm",
                schema: "ref",
                table: "PaymentMethods");

            migrationBuilder.DropColumn(
                name: "EoriNumber",
                schema: "core",
                table: "Contractors");
        }
    }
}
