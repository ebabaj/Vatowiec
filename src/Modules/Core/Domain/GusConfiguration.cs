namespace Vatowiec.Core.Domain;

// One secret for the installation, never a company-scoped entity.
public sealed class GusConfiguration
{
    // ADR-051: domyślny próg zgodności nazwy (w procentach) przy wyborze podmiotu, gdy GUS
    // zwróci kilka podmiotów dla jednego NIP.
    public const byte DefaultNameMatchThreshold = 50;

    public int SingletonKey { get; private set; } = 1;
    public string? ProtectedApiKey { get; private set; }
    public byte NameMatchThreshold { get; private set; } = DefaultNameMatchThreshold;
    public byte[] RowVersion { get; private set; } = [];
    public void SetKey(string? protectedKey) => ProtectedApiKey = protectedKey;

    public void SetNameMatchThreshold(int percent)
    {
        if (percent is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(percent), "Próg zgodności nazwy: od 1 do 100%.");
        NameMatchThreshold = (byte)percent;
    }
}
