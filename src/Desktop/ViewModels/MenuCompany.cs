using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Firma na liście u góry menu; IsCurrent — otwarta teraz.
public sealed record MenuCompany(CompanyResponse Company, bool IsCurrent);
