using System.Linq.Expressions;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-057 krok 2: klucze sortowania tabeli kursów NBP (kolumny TableCatalog.CurrencyRates).
public static class ExchangeRateTableQuery
{
    public static LambdaExpression SortKey(string id) => id switch
    {
        "CurrencyCode" => Key(x => x.CurrencyCode),
        "Table" => Key(x => x.TableType),
        "TableNumber" => Key(x => x.TableNumber),
        "EffectiveDate" => Key(x => x.EffectiveDate),
        "TradingDate" => Key(x => x.TradingDate),
        "Mid" => Key(x => x.Mid),
        "Bid" => Key(x => x.Bid),
        "Ask" => Key(x => x.Ask),
        _ => throw new ArgumentException("Nieznana kolumna sortowania.")
    };
    public static readonly LambdaExpression UniqueKey = Key(x => x.Id);
    private static LambdaExpression Key<TKey>(Expression<Func<ExchangeRate, TKey>> key) => key;
}
