using Microsoft.Extensions.Configuration;
using Vatowiec.Api.Security;

namespace Vatowiec.Tests;

// ADR-054: bezczynność i górna granica sesji.
public sealed class SessionLifetimeTests
{
    private static readonly DateTimeOffset Login = new(2099, 1, 4, 8, 0, 0, TimeSpan.Zero);

    private static SessionLifetime From(params (string Key, string Value)[] values) =>
        SessionLifetime.From(new ConfigurationBuilder().AddInMemoryCollection(values.Select(x => new KeyValuePair<string, string?>(x.Key, x.Value))).Build());

    [Fact]
    public void Defaults_Are30MinutesIdleAnd12HoursMaximum()
    {
        var lifetime = From();
        Assert.Equal(TimeSpan.FromMinutes(30), lifetime.Idle);
        Assert.Equal(TimeSpan.FromHours(12), lifetime.Max);
    }

    [Fact]
    public void Configuration_IsClampedAndIdleNeverExceedsMaximum()
    {
        var wide = From(("Authentication:SessionMinutes", "500"), ("Authentication:SessionMaxHours", "100"));
        Assert.Equal((TimeSpan.FromMinutes(120), TimeSpan.FromHours(24)), (wide.Idle, wide.Max));
        var narrow = From(("Authentication:SessionMinutes", "0"), ("Authentication:SessionMaxHours", "0"));
        Assert.Equal((TimeSpan.FromMinutes(1), TimeSpan.FromHours(1)), (narrow.Idle, narrow.Max));
        var capped = From(("Authentication:SessionMinutes", "120"), ("Authentication:SessionMaxHours", "1"));
        Assert.Equal(TimeSpan.FromHours(1), capped.Idle);
    }

    // ADR-054 §6: instalacja na jednym komputerze nie wylogowuje po bezczynności; inne ustawienia sesji jej nie skracają.
    [Fact]
    public void EndsWithProgram_HasNoIdleLogout()
    {
        var lifetime = From(("Authentication:EndsWithProgram", "true"), ("Authentication:SessionMinutes", "5"), ("Authentication:SessionMaxHours", "1"));
        Assert.Equal((SessionLifetime.ProgramLimit, SessionLifetime.ProgramLimit, true), (lifetime.Idle, lifetime.Max, lifetime.EndsWithProgram));
        Assert.Equal(Login.AddDays(30), lifetime.Extend(Login, Login.AddDays(2)));
        Assert.False(From(("Authentication:EndsWithProgram", "false")).EndsWithProgram);
    }

    [Fact]
    public void Extend_MovesIdleExpiryButNotPastMaximum()
    {
        var lifetime = From();
        Assert.Equal(Login.AddHours(3).AddMinutes(30), lifetime.Extend(Login, Login.AddHours(3)));
        Assert.Equal(Login.AddHours(12), lifetime.Extend(Login, Login.AddHours(11).AddMinutes(45)));
    }
}
