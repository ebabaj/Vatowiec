using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-057 krok 3: autofiltr po stronie serwera. Klucze kolumn pochodzą z mapy danej tabeli,
// wartości filtrów trafiają do SQL wyłącznie jako parametry (pole obiektu, nie stała w tekście),
// więc identyfikatory (np. PESEL) nie pojawiają się w logowanym poleceniu.
public static class TableFiltering
{
    public static IQueryable<T> Apply<T>(IQueryable<T> rows, TableFilter[]? filters, Func<string, LambdaExpression> key)
    {
        foreach (var filter in filters ?? [])
        {
            var lambda = key(filter.Column);
            var method = typeof(TableFiltering).GetMethod(nameof(Predicate), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(typeof(T), lambda.ReturnType);
            rows = rows.Where((Expression<Func<T, bool>>)method.Invoke(null, [lambda, filter])!);
        }
        return rows;
    }

    // Wartości kolumny z liczbą wierszy (po pozostałych filtrach). Tekst można zawęzić wyszukiwaniem.
    public static async Task<TableColumnValuesResponse> Values<T>(IQueryable<T> rows, string column, LambdaExpression key, string? search, CancellationToken ct)
    {
        var method = typeof(TableFiltering).GetMethod(nameof(Distinct), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .MakeGenericMethod(typeof(T), key.ReturnType);
        var found = await (Task<List<(object? Key, int Count)>>)method.Invoke(null, [rows, key, search?.Trim(), ct])!;
        var merged = found.GroupBy(x => TableFilters.Canonical(x.Key)).Select(g => new TableColumnValue(g.Key, g.Sum(x => x.Count))).ToList();
        var more = merged.Count > TableFilters.ValueListLimit;
        return new(column, merged.Where(x => x.Value != null).Take(TableFilters.ValueListLimit).Concat(merged.Where(x => x.Value == null)).ToArray(), more);
    }

    private static async Task<List<(object? Key, int Count)>> Distinct<T, TKey>(IQueryable<T> rows, Expression<Func<T, TKey>> key, string? search, CancellationToken ct)
    {
        var values = rows.Select(key);
        if (typeof(TKey) == typeof(string) && !string.IsNullOrEmpty(search))
        {
            var box = new Box<string>(search);
            var parameter = Expression.Parameter(typeof(TKey), "value");
            var contains = Expression.AndAlso(Expression.NotEqual(parameter, Expression.Constant(null, typeof(TKey))),
                Expression.Call(parameter, nameof(string.Contains), Type.EmptyTypes, Expression.Field(Expression.Constant(box), nameof(Box<string>.Value))));
            values = values.Where(Expression.Lambda<Func<TKey, bool>>(contains, parameter));
        }
        var groups = await values.GroupBy(x => x).Select(g => new { g.Key, Count = g.Count() })
            .OrderBy(x => x.Key).Take(TableFilters.ValueListLimit + 2).ToListAsync(ct);
        return groups.Select(x => ((object?)x.Key, x.Count)).ToList();
    }

    private static Expression<Func<T, bool>> Predicate<T, TKey>(Expression<Func<T, TKey>> key, TableFilter filter)
    {
        var body = key.Body;
        var type = typeof(TKey);
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        Expression? match = null;
        Expression Or(Expression? left, Expression right) => left == null ? right : Expression.OrElse(left, right);
        Expression Field<TValue>(TValue value) => Expression.Convert(Expression.Field(Expression.Constant(new Box<TValue>(value)), nameof(Box<TValue>.Value)), type);

        if (filter.Values is { Length: > 0 })
        {
            var list = filter.Values.Select(v => (TKey)Parse(v, underlying, upper: false)!).ToList();
            var source = Expression.Field(Expression.Constant(new Box<List<TKey>>(list)), nameof(Box<List<TKey>>.Value));
            match = Or(match, Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [type], source, body));
        }
        else if (filter.Values is { Length: 0 } && !filter.Empty) match = Expression.Constant(false);
        if (filter.Empty && (!type.IsValueType || Nullable.GetUnderlyingType(type) != null))
        {
            Expression empty = Expression.Equal(body, Expression.Constant(null, type));
            if (type == typeof(string)) empty = Expression.OrElse(empty, Expression.Equal(body, Expression.Constant("")));
            match = Or(match, empty);
        }
        if (filter.Values == null && !filter.Empty) match = null;
        Expression? range = null;
        if (filter.From != null)
            range = Expression.GreaterThanOrEqual(body, Bound(filter.From, underlying, upper: false));
        if (filter.To != null)
        {
            // Data z godziną: „do” obejmuje cały dzień (granica wyłączna — początek dnia następnego).
            var to = underlying == typeof(DateTimeOffset)
                ? Expression.LessThan(body, Bound(filter.To, underlying, upper: true))
                : Expression.LessThanOrEqual(body, Bound(filter.To, underlying, upper: false));
            range = range == null ? to : Expression.AndAlso(range, to);
        }
        var result = match == null ? range : range == null ? match : Expression.AndAlso(match, range);
        return Expression.Lambda<Func<T, bool>>(result ?? Expression.Constant(true), key.Parameters);

        Expression Bound(string text, Type kind, bool upper) => kind switch
        {
            _ when kind == typeof(DateOnly) => Field((DateOnly)Parse(text, kind, upper)!),
            _ when kind == typeof(DateTimeOffset) => Field((DateTimeOffset)Parse(text, kind, upper)!),
            _ when kind == typeof(decimal) => Field((decimal)Parse(text, kind, upper)!),
            _ when kind == typeof(int) => Field((int)Parse(text, kind, upper)!),
            _ when kind == typeof(long) => Field((long)Parse(text, kind, upper)!),
            _ => throw new ArgumentException("Zakres nie dotyczy tej kolumny.")
        };
    }

    private static object? Parse(string text, Type kind, bool upper)
    {
        if (kind == typeof(string)) return text;
        if (kind == typeof(bool)) return text == "true";
        if (kind == typeof(DateOnly)) return DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (kind == typeof(DateTimeOffset))
        {
            var day = DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            // Dzień czasu polskiego — taki, jaki widać w tabeli.
            return PolishTime.StartOfDay(upper ? day.AddDays(1) : day);
        }
        if (kind == typeof(decimal)) return decimal.Parse(text, TableFilters.NumberStyle, CultureInfo.InvariantCulture);
        if (kind == typeof(int)) return int.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (kind == typeof(long)) return long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        throw new ArgumentException("Nieobsługiwany typ kolumny filtru.");
    }

    private sealed class Box<TValue>(TValue value)
    {
        public readonly TValue Value = value;
    }
}
