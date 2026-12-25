using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-072: tabela wytworzonych deklaracji. Treść plików — w rocznej bazie plików (ADR-073), tu tylko skróty.
internal sealed class DeclarationConfiguration : IEntityTypeConfiguration<Declaration>
{
    public void Configure(EntityTypeBuilder<Declaration> b)
    {
        b.ToTable("Declarations", "tax", t =>
        {
            t.HasCheckConstraint("CK_Declarations_FormCode", DocumentModel.NotBlank("FormCode"));
            t.HasCheckConstraint("CK_Declarations_Period", "[Period] IS NULL OR (" + VatRegisterModel.PeriodCheck + ")");
            t.HasCheckConstraint("CK_Declarations_PeriodRange", "([PeriodFrom] IS NULL AND [PeriodTo] IS NULL) OR ([PeriodFrom] IS NOT NULL AND [PeriodTo] IS NOT NULL AND [PeriodFrom] <= [PeriodTo] AND YEAR([PeriodFrom]) = YEAR([PeriodTo]))");
            t.HasCheckConstraint("CK_Declarations_Status", "[Status] IN ('Created', 'Sent', 'Processing', 'Accepted', 'Rejected')");
            t.HasCheckConstraint("CK_Declarations_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_Declarations_GatewayEnvironment", "[GatewayEnvironment] IS NULL OR [GatewayEnvironment] IN ('Production', 'Test')");
            t.HasCheckConstraint("CK_Declarations_FileStore", "([FileSha256] IS NULL AND [UpoSha256] IS NULL AND [UpoPdfSha256] IS NULL) OR [FileStoreYear] IS NOT NULL");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.FormCode).HasColumnType("varchar(30)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.FormVariant).HasColumnType("varchar(30)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.PeriodFrom).HasColumnType("date");
        b.Property(x => x.PeriodTo).HasColumnType("date");
        b.Property(x => x.CaseNumber).HasMaxLength(100);
        b.Property(x => x.DocumentNumber).HasMaxLength(60);
        b.Property(x => x.TaxId).HasMaxLength(30);
        b.Property(x => x.TaxOfficeCode).HasColumnType("varchar(4)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.SystemName).HasMaxLength(256);
        b.Property(x => x.FileName).HasMaxLength(260);
        b.Property(x => x.FilePath).HasMaxLength(1000);
        b.Property(x => x.ComputerName).HasMaxLength(100);
        b.Property(x => x.FileSha256).HasColumnType("binary(32)");
        b.Property(x => x.FileCreatedAt).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.Status).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.StatusChangedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.ReferenceNumber).HasMaxLength(100);
        b.Property(x => x.SentAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.GatewayStatusText).HasMaxLength(1000);
        b.Property(x => x.GatewayCheckedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.GatewayEnvironment).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.UpoReceivedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.UpoReceiptDate).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.UpoReferenceNumber).HasMaxLength(100);
        b.Property(x => x.UpoDocumentHash).HasMaxLength(200);
        b.Property(x => x.UpoTaxOfficeCode).HasColumnType("varchar(4)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.UpoFileName).HasMaxLength(260);
        b.Property(x => x.UpoSha256).HasColumnType("binary(32)");
        b.Property(x => x.UpoPdfFileName).HasMaxLength(260);
        b.Property(x => x.UpoPdfSha256).HasColumnType("binary(32)");
        b.Property(x => x.TaxDue).HasPrecision(18, 2);
        b.Property(x => x.Surplus).HasPrecision(18, 2);
        b.Property(x => x.CarryForward).HasPrecision(18, 2);
        b.Property(x => x.PreviousSurplus).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        // Ten sam plik (skrót) nie trafia do tabeli drugi raz (ADR-072 §2.4).
        b.HasIndex(x => x.FileSha256).IsUnique().HasFilter("[FileSha256] IS NOT NULL");
        b.HasOne<Declaration>().WithMany().HasForeignKey(x => x.CorrectsDeclarationId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.Period, x.Id });
    }
}

// ADR-075 §8: wiersze ewidencji w wytworzonym pliku JPK (Lp. pliku). Usunięcie niewysłanej deklaracji usuwa jej wiersze.
internal sealed class DeclarationEntryConfiguration : IEntityTypeConfiguration<DeclarationEntry>
{
    public void Configure(EntityTypeBuilder<DeclarationEntry> b)
    {
        b.ToTable("DeclarationEntries", "tax", t =>
        {
            t.HasCheckConstraint("CK_DeclarationEntries_Register", "[Register] IN ('Sale', 'Purchase')");
            t.HasCheckConstraint("CK_DeclarationEntries_LineNumber", "[LineNumber] > 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Register).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.KsefMarker).HasColumnType("varchar(64)").UseCollation(DocumentModel.Bin2);
        b.HasOne<Declaration>().WithMany().HasForeignKey(x => x.DeclarationId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.DeclarationId, x.EntryId }).IsUnique();
        b.HasIndex(x => x.EntryId);
    }
}

// ADR-073: katalog rocznych baz plików firmy.
internal sealed class FileStoreConfiguration : IEntityTypeConfiguration<FileStore>
{
    public void Configure(EntityTypeBuilder<FileStore> b)
    {
        b.ToTable("FileStores", "core", t =>
        {
            t.HasCheckConstraint("CK_FileStores_Year", "[Year] BETWEEN 2000 AND 9999");
            t.HasCheckConstraint("CK_FileStores_State", "[State] IN ('Active', 'Deleted')");
            t.HasCheckConstraint("CK_FileStores_Deleted", "([State] = 'Deleted' AND [DeletedAtUtc] IS NOT NULL) OR ([State] = 'Active' AND [DeletedAtUtc] IS NULL)");
        });
        b.HasKey(x => x.Year); b.Property(x => x.Year).ValueGeneratedNever();
        b.Property(x => x.DatabaseName).HasMaxLength(128);
        b.Property(x => x.State).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.DeletedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.DeletedByName).HasMaxLength(256);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.DatabaseName).IsUnique();
    }
}

// ADR-076: próby wysyłki deklaracji przez bramkę JPK MF. Usunięcie (niewysłanej) deklaracji usuwa jej próby.
internal sealed class DeclarationSubmissionConfiguration : IEntityTypeConfiguration<DeclarationSubmission>
{
    public void Configure(EntityTypeBuilder<DeclarationSubmission> b)
    {
        b.ToTable("DeclarationSubmissions", "tax", t =>
        {
            t.HasCheckConstraint("CK_DeclarationSubmissions_Environment", "[Environment] IN ('Production', 'Test')");
            t.HasCheckConstraint("CK_DeclarationSubmissions_DocumentType", "[DocumentType] IN ('JPK', 'JPKAH')");
            t.HasCheckConstraint("CK_DeclarationSubmissions_Method", "[Method] IN ('AuthData', 'Signature')");
            t.HasCheckConstraint("CK_DeclarationSubmissions_Status", "[Status] IN ('ToSign', 'Ready', 'Sending', 'Sent', 'Failed', 'Cancelled')");
            t.HasCheckConstraint("CK_DeclarationSubmissions_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Environment).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Method).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Status).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.DocumentType).HasColumnType("varchar(8)").UseCollation(DocumentModel.Bin2).HasDefaultValue(JpkDocumentTypes.Standard);
        b.Property(x => x.InitUpload).HasColumnType("varbinary(max)");
        b.Property(x => x.SignedInitUpload).HasColumnType("varbinary(max)");
        b.Property(x => x.SignerName).HasMaxLength(256);
        b.Property(x => x.SignatureForm).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.SignedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.DocumentFileName).HasMaxLength(60);
        b.Property(x => x.ReferenceNumber).HasMaxLength(100);
        b.Property(x => x.BlobNames).HasMaxLength(4000);
        b.Property(x => x.SessionExpiresAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.GatewayStatusText).HasMaxLength(1000);
        b.Property(x => x.GatewayCheckedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.Error).HasMaxLength(2000);
        b.Property(x => x.NextAttemptAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.SentAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        DocumentModel.Tracked(b);
        b.HasOne<Declaration>().WithMany().HasForeignKey(x => x.DeclarationId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.DeclarationId, x.Id });
        b.HasIndex(x => x.Status);
    }
}

internal sealed class DeclarationSubmissionPartConfiguration : IEntityTypeConfiguration<DeclarationSubmissionPart>
{
    public void Configure(EntityTypeBuilder<DeclarationSubmissionPart> b)
    {
        b.ToTable("DeclarationSubmissionParts", "tax", t => t.HasCheckConstraint("CK_DeclarationSubmissionParts_OrdinalNumber", "[OrdinalNumber] > 0"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.FileName).HasColumnType("varchar(60)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Md5Base64).HasColumnType("varchar(24)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Content).HasColumnType("varbinary(max)");
        b.HasOne<DeclarationSubmission>().WithMany().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.SubmissionId, x.OrdinalNumber }).IsUnique();
    }
}

// ADR-076 §4.1: kwota przychodu do danych autoryzujących — jeden wiersz na rok zeznania.
internal sealed class AuthorizationIncomeConfiguration : IEntityTypeConfiguration<AuthorizationIncome>
{
    public void Configure(EntityTypeBuilder<AuthorizationIncome> b)
    {
        b.ToTable("AuthorizationIncomes", "tax", t =>
        {
            t.HasCheckConstraint("CK_AuthorizationIncomes_Year", "[Year] BETWEEN 2000 AND 9999");
            t.HasCheckConstraint("CK_AuthorizationIncomes_Amount", "[Amount] >= 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Year).IsUnique();
    }
}

// ADR-096: jedna decyzja na dokument i część informacji; niewykazanie wymaga powodu.
internal sealed class EuSummaryDecisionConfiguration : IEntityTypeConfiguration<EuSummaryDecisionRow>
{
    public void Configure(EntityTypeBuilder<EuSummaryDecisionRow> b)
    {
        b.ToTable("EuSummaryDecisions", "tax", t =>
        {
            t.HasCheckConstraint("CK_EuSummaryDecisions_Part", "[Part] IN ('Supply', 'Acquisition', 'Service')");
            t.HasCheckConstraint("CK_EuSummaryDecisions_Reason", "[IsIncluded] = 1 OR LEN(LTRIM([Reason])) > 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Part).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Reason).HasMaxLength(500);
        DocumentModel.Tracked(b);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.DocumentId, x.Part }).IsUnique();
    }
}
