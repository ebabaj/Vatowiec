namespace Vatowiec.Desktop.ViewModels;

// Stabilizacja 3 (§4.2): jeden stan aktywnego ekranu zamiast osobnej flagi każdego ekranu.
// Naraz widać jeden ekran; nakładkami poza tym stanem są karta kontrahenta (editor) i wymuszona zmiana hasła.
public enum ActiveScreen
{
    Dashboard,
    Contractors,
    CompanySettings,
    CompanyBackups,
    Currencies,
    // Cały obszar DOKUMENTY; który ekran obszaru jest otwarty, mówi jego model widoku (documents, ksef…).
    DocumentArea,
    InstallationSettings,
    Users,
    PasswordPolicy,
    CompanyOperations,
    ServerCertificate,
    ExchangeRates,
    OwnPassword,
}

public sealed partial class MainViewModel
{
    private ActiveScreen screen;

    // Ekrany „Ustawień instalacji” — dostępne także bez otwartej firmy.
    private bool IsInstallationArea => screen is ActiveScreen.InstallationSettings or ActiveScreen.Users or ActiveScreen.PasswordPolicy
        or ActiveScreen.CompanyOperations or ActiveScreen.ServerCertificate or ActiveScreen.ExchangeRates;

    private void Show(ActiveScreen value) => screen = value;

    // Zamknięcie ekranu wraca na pulpit tylko wtedy, gdy to on jest aktywny — inny otwarty ekran zostaje.
    private void Leave(ActiveScreen value)
    {
        if (screen == value) screen = ActiveScreen.Dashboard;
    }
}
