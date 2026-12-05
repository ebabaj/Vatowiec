using System.Linq.Expressions;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-057 krok 2: sortowanie zapytania według kolumn tabeli. Klucze podaje mapa kolumn danej
// tabeli (nieznana kolumna nie dochodzi do SQL). Puste wartości zawsze na końcu, jak w arkuszu;
// na końcu klucz jednoznaczny, żeby doczytywanie kolejnych wierszy było stabilne.
public static class TableSorting
{
    // leading — klucze przed sortowaniem użytkownika (np. dokumenty bez wybranej daty zawsze na górze).
    public static IOrderedQueryable<T> Apply<T>(IQueryable<T> rows, TableSort[] sort, Func<string, LambdaExpression> key, LambdaExpression unique,
        params LambdaExpression[] leading)
    {
        var first = true;
        foreach (var lead in leading)
        {
            rows = Order(rows, lead, false, first);
            first = false;
        }
        foreach (var item in sort)
        {
            var lambda = key(item.Column);
            if (Nullable(lambda.ReturnType))
            {
                rows = Order(rows, EmptyFlag(lambda), false, first);
                first = false;
            }
            rows = Order(rows, lambda, item.Descending, first);
            first = false;
        }
        return Order(rows, unique, false, first);
    }

    private static bool Nullable(Type type) => !type.IsValueType || System.Nullable.GetUnderlyingType(type) != null;

    private static LambdaExpression EmptyFlag(LambdaExpression key)
    {
        Expression empty = Expression.Equal(key.Body, Expression.Constant(null, key.ReturnType));
        if (key.ReturnType == typeof(string)) empty = Expression.OrElse(empty, Expression.Equal(key.Body, Expression.Constant("")));
        return Expression.Lambda(Expression.Condition(empty, Expression.Constant(1), Expression.Constant(0)), key.Parameters);
    }

    private static IOrderedQueryable<T> Order<T>(IQueryable<T> rows, LambdaExpression key, bool descending, bool first)
    {
        var method = first ? (descending ? "OrderByDescending" : "OrderBy") : (descending ? "ThenByDescending" : "ThenBy");
        var call = Expression.Call(typeof(Queryable), method, [typeof(T), key.ReturnType], rows.Expression, Expression.Quote(key));
        return (IOrderedQueryable<T>)rows.Provider.CreateQuery<T>(call);
    }
}
