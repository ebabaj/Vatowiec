using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Fluid;
using Fluid.Values;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-105 §10: treść SMS-a z szablonu firmy — ten sam język (Liquid) i silnik co wydruki (ADR-083), ale zwykły tekst i ciasne limity. Brak wartości nigdy nie
// znika po cichu: w treści zostaje „[PIT-4: brak]”, a nieznana nazwa zmiennej jest błędem szablonu.
public static partial class SmsTemplateEngine
{
    public sealed record Result(string? Text, string? Problem);

    private static readonly TemplateOptions Options = new TemplateOptionsBuilder()
        .WithMaxRecursion(20)
        .WithMaxSteps(20_000)
        .WithMaxOutputSize(20_000)
        .WithMaxCollectionSize(1_000)
        .WithStrictFilters(true)
        .ConfigureMemberAccess(x =>
        {
            x.Register<SmsTemplateDue, string>("nazwa", d => d.Name);
            x.Register<SmsTemplateDue, string>("kwota", d => d.Amount);
            x.Register<SmsTemplateDue, string>("okres", d => d.Period);
            x.Register<SmsTemplateDue, string>("termin", d => d.Date);
        }).Build();

    // Wartość, której nie ma: w warunku „nie”, a wypisana — widoczna luka (także w polach, np. vat.kwota).
    private sealed class Missing(string name) : FluidValue
    {
        public override FluidValues Type => FluidValues.Nil;
        public override bool Equals(FluidValue? other) => other is null || other.IsNil();
        public override bool ToBooleanValue(TemplateContext context) => false;
        public override decimal ToNumberValue(TemplateContext context) => 0;
        public override string ToStringValue(TemplateContext context) => SmsTemplates.Gap(name);
        public override object ToObjectValue(TemplateContext context) => SmsTemplates.Gap(name);
        public override ValueTask<FluidValue> GetValueAsync(string member, TemplateContext context) => new(this);
        public override ValueTask WriteToAsync(IFluidOutput output, TextEncoder encoder, TemplateContext context)
        {
            output.Write(SmsTemplates.Gap(name));
            return default;
        }
    }

    public static async Task<Result> Render(string? content, SmsTemplateData data)
    {
        if (string.IsNullOrWhiteSpace(content)) return new(null, "Szablon jest pusty.");
        if (content.Length > SmsTemplates.MaxContent) return new(null, $"Szablon jest za długi — może mieć najwyżej {SmsTemplates.MaxContent} znaków.");
        if (!PrintEngine.Parser.TryParse(content, out var template, out var error)) return new(null, "Błąd składni szablonu: " + error);
        var context = new TemplateContext(Options);
        HashSet<string> unknown = new(StringComparer.Ordinal);
        context.Undefined = (name, _) => { unknown.Add(name); return new(NilValue.Instance); };
        context.SetValue("firma", data.Company);
        context.SetValue("wlasciciel", data.Recipient);
        context.SetValue("okres", data.Period is { } period ? StringValue.Create(period) : NilValue.Instance);
        context.SetValue("termin", data.Date);
        context.SetValue("naleznosci", data.Dues);
        foreach (var x in data.Variables) context.SetValue(x.Code, x.Due is { } due ? FluidValue.Create(due, Options) : x.Value is { } value ? StringValue.Create(value) : new Missing(x.Name));
        try
        {
            var text = SmsText.Clean(await template!.RenderAsync(context, NullEncoder.Default));
            return unknown.Count > 0 ? new(null, $"Szablon używa nieznanej nazwy: {string.Join(", ", unknown.Order(StringComparer.Ordinal))}.") : new(text, null);
        }
        catch (Exception problem) when (problem is not OutOfMemoryException) { return new(null, "Szablonu nie da się wypełnić (komunikat silnika szablonów: " + problem.Message + ")."); }
    }

    // Kontrola przy zapisie: szablon musi działać z kompletem danych i wtedy, gdy SMS mówi tylko o jednym podatku.
    public static async Task<Result> Test(string? content, string company, IReadOnlyCollection<SmsItem> items, string? dateFormat)
    {
        static TaxDeadline Sample(string kind, int day, decimal amount) => new(kind, 202611, null, new(2026, 12, day), new(2026, 12, day), "", "listopad 2026", null, amount, TaxDeadlineStates.Open, null, "");
        TaxDeadline[] all = [Sample(TaxDeadlineKinds.IncomeTax, 21, 1234m), Sample(TaxDeadlineKinds.LumpSum, 21, 1850.50m), Sample(TaxDeadlineKinds.VatPayment, 28, 12500m)];
        TaxSmsValue[] values = [.. items.Where(x => !SmsItems.IsBuiltIn(x.Code)).Select(x => new TaxSmsValue(x.Code, 3456.70m, x.Name, new(2026, 12, 15)))];
        var full = await Render(content, TaxSmsComposer.Data(company, "Jan Kowalski", all, items, dateFormat, values)!);
        if (full.Problem is not null) return full;
        var single = await Render(content, TaxSmsComposer.Data(company, "Jan Kowalski", [all[2]], items, dateFormat, [])!);
        return single.Problem is not null ? single : full;
    }

    // Czy szablon korzysta ze zmiennej: szukana tylko w znacznikach, nie w zwykłym tekście.
    public static bool Uses(string content, string code) => Tags().Matches(content).Any(x => Regex.IsMatch(x.Value, $@"\b{Regex.Escape(code)}\b"));

    [GeneratedRegex(@"\{\{.*?\}\}|\{%.*?%\}", RegexOptions.Singleline)]
    private static partial Regex Tags();
}
