using System.Globalization;

namespace Vatowiec.Tests;

// Wykonuje działanie jak na komputerze z angielskim Windows (jak serwer CI): komunikaty programu mają mimo to polski zapis kwot.
internal static class EnglishSystem
{
    public static T Run<T>(Func<T> action)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            return action();
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }
}
