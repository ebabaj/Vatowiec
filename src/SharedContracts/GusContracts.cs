namespace Vatowiec.SharedContracts;

public sealed record GusConfigurationResponse(bool IsConfigured, string? RowVersion, string Environment, int NameMatchThreshold = 50);
// ADR-051: próg zgodności nazwy (1–100%) przy wyborze jednego z kilku podmiotów zwróconych przez GUS.
public sealed record SaveGusNameMatchRequest(int Threshold, string? RowVersion);
public sealed class SaveGusKeyRequest
{
    public string ApiKey { get; set; } = "";
    public string? RowVersion { get; set; }
    public override string ToString() => "SaveGusKeyRequest [REDACTED]";
}
public sealed record DeleteGusKeyRequest(string? RowVersion, bool Confirm);
