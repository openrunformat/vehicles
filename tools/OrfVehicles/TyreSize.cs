using System.Globalization;
using System.Text.RegularExpressions;

namespace OrfVehicles;

/// <summary>
/// A tyre size in the notation of the Open Run Format tyre registry (see its CONTRIBUTING.md, "Sizes"; this copy must
/// accept exactly the same sizes and build the same keys), without load index or speed symbol. Only
/// digits, <c>/</c>, <c>x</c>, a decimal point, one space and a construction letter (<c>R</c>, <c>D</c> or <c>B</c>)
/// directly followed by the rim diameter in inches. ZR is not written: it is the <c>zr</c> flag of the size.
/// <list type="bullet">
/// <item><see cref="TyreSizeForm.Metric"/>: <c>265/35 R20</c>, <c>225/45 R17</c>, <c>155/80 D13</c>, or without
/// aspect ratio <c>165 R15</c> (section width in millimetres, aspect ratio in percent);</item>
/// <item><see cref="TyreSizeForm.Racing"/>: <c>27/65 R18</c> (centimetres, numbers below 100) or <c>325/705 R18</c>
/// (millimetres): tread width / overall diameter. The second number is not an aspect ratio;</item>
/// <item><see cref="TyreSizeForm.Inch"/>: <c>20.0x7.0 D13</c> (overall diameter x width, inches) or <c>6.00 D13</c>
/// (width only, inches). Whether that width is the section or the tread width is not confirmed: it is kept as a
/// nominal width, compared only with other inch sizes.</item>
/// </list>
/// </summary>
public enum TyreSizeForm { Metric, Racing, Inch }

public sealed partial record TyreSize(
    string Text,
    TyreSizeForm Form,
    decimal Width,
    int? Aspect,
    decimal? Diameter,
    string Unit,
    string Construction,
    decimal RimIn)
{
    private const string Rim = @"(?<rim>[1-9][0-9](?:\.5)?)";

    [GeneratedRegex(@"\A(?<w>[1-9][0-9]{2})(?:/(?<a>[1-9][0-9]))? (?<c>[RDB])" + Rim + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex MetricForm();

    [GeneratedRegex(@"\A(?:(?<w>[1-9][0-9])/(?<d>[1-9][0-9])|(?<w>[1-9][0-9]{2})/(?<d>[1-9][0-9]{2})) (?<c>[RD])" + Rim + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex RacingForm();

    [GeneratedRegex(@"\A(?:(?<d>[1-9][0-9](?:\.[0-9])?)x(?<w>[1-9][0-9]?(?:\.[0-9]{1,2})?) (?<c>[RD])|(?<w>[1-9][0-9]?\.[0-9]{2}) (?<c>[RDB]))" + Rim + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex InchForm();

    public const decimal MinRimIn = 10;
    public const decimal MaxRimIn = 30;

    private static decimal Num(Group g) => decimal.Parse(g.Value, CultureInfo.InvariantCulture);
    private static string Fmt(decimal d, string format) => d.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>Millimetres per inch.</summary>
    public const decimal MmPerInch = 25.4m;

    /// <summary>The aspect ratios of metric sizes.</summary>
    public const int MinAspect = 20;
    public const int MaxAspect = 95;

    private static int RoundMm(decimal mm) => (int)Math.Round(mm, MidpointRounding.AwayFromZero);

    private decimal WidthInMm => Unit switch { "cm" => Width * 10, "in" => Width * MmPerInch, _ => Width };

    /// <summary>The width in the size, in millimetres, rounded to the nearest millimetre: the section width of metric
    /// sizes, the tread width of racing sizes and the nominal width of inch sizes.</summary>
    public int WidthMm => RoundMm(WidthInMm);

    /// <summary>Nominal section width in millimetres (metric sizes); null for the others.</summary>
    public int? SectionWidthMm => Form == TyreSizeForm.Metric ? WidthMm : null;

    /// <summary>Nominal tread width in millimetres (racing sizes); null for the others.</summary>
    public int? TreadWidthMm => Form == TyreSizeForm.Racing ? WidthMm : null;

    /// <summary>Nominal width in millimetres of inch sizes, which may be a section or a tread width; null for the others.</summary>
    public int? NominalWidthMm => Form == TyreSizeForm.Inch ? WidthMm : null;

    /// <summary>Rim diameter in millimetres (rim inches x 25.4).</summary>
    public decimal RimMm => RimIn * MmPerInch;

    /// <summary>
    /// Overall diameter in millimetres, rounded to the nearest millimetre: given by racing and inch sizes, computed for
    /// metric ones (rim + 2 x width x aspect ratio). Null when the size does not give it: metric sizes without aspect
    /// ratio (<c>165 R15</c>) and inch sizes that give only a width (<c>6.00 D13</c>).
    /// </summary>
    public int? DiameterMm => Form switch
    {
        TyreSizeForm.Metric => Aspect is { } a ? RoundMm(RimMm + 2 * Width * a / 100) : null,
        TyreSizeForm.Racing => RoundMm(Unit == "cm" ? Diameter!.Value * 10 : Diameter!.Value),
        _ => Diameter is { } d ? RoundMm(d * MmPerInch) : null,
    };

    /// <summary>
    /// Aspect ratio in percent (sidewall height over section width), as written in metric sizes. Null for the others:
    /// racing and inch sizes do not give a section width.
    /// </summary>
    public int? AspectPct => Form == TyreSizeForm.Metric ? Aspect : null;

    // Sidewall height over the width in the size, for the consistency check of every form.
    private decimal? SidewallPct => DiameterMm is { } d ? (d - RimMm) / 2 / WidthMm * 100 : null;

    /// <summary><c>radial</c> (R), <c>bias</c> (D) or <c>bias-belted</c> (B).</summary>
    public string ConstructionKind => Construction switch { "D" => "bias", "B" => "bias-belted", _ => "radial" };

    /// <summary>
    /// The canonical key, built from the nominal values in millimetres: <c>s</c> (section width, metric sizes), <c>t</c>
    /// (tread width, racing sizes) or <c>n</c> (nominal width, inch sizes), the width, <c>/</c> and the overall diameter when known, a space, the construction letter and the
    /// rim in inches: <c>s265/694 R20</c>, <c>t270/650 R18</c>, <c>n152 D13</c>. Two sizes with the same key are the
    /// same size, whatever notation the maker used (<c>27/65 R18</c> is <c>270/650 R18</c>); widths of different kinds
    /// are never compared. Diagonal and bias-belted sizes keep their letter.
    /// </summary>
    public string Key
    {
        get
        {
            var rim = RimIn.ToString("0.#", CultureInfo.InvariantCulture);
            var w = $"{Form switch { TyreSizeForm.Racing => "t", TyreSizeForm.Inch => "n", _ => "s" }}{WidthMm}";
            return DiameterMm is { } d ? $"{w}/{d} {Construction}{rim}" : $"{w} {Construction}{rim}";
        }
    }

    /// <summary>The sidewall heights, in percent of the width, a real tyre can have; outside them the printed numbers are
    /// inconsistent.</summary>
    public const decimal MinSidewallPct = 15;
    public const decimal MaxSidewallPct = 110;

    /// <summary>Parses <paramref name="text"/>; returns null and an explanation when it is not in the registry's notation.</summary>
    public static TyreSize? TryParse(string text, out string? problem)
    {
        problem = null;
        TyreSize? size = null;
        if (MetricForm().Match(text) is { Success: true } m)
        {
            int? aspect = m.Groups["a"].Success ? int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture) : null;
            size = new TyreSize(text, TyreSizeForm.Metric, Num(m.Groups["w"]), aspect, null, "mm", m.Groups["c"].Value, Num(m.Groups["rim"]));
        }
        else if (RacingForm().Match(text) is { Success: true } r)
        {
            size = new TyreSize(text, TyreSizeForm.Racing, Num(r.Groups["w"]), null, Num(r.Groups["d"]),
                r.Groups["w"].Value.Length == 2 ? "cm" : "mm", r.Groups["c"].Value, Num(r.Groups["rim"]));
            if (size.Diameter <= size.Width)
                problem = $"'{text}': a racing size is written tread width / overall diameter, and the diameter must be larger.";
        }
        else if (InchForm().Match(text) is { Success: true } i)
        {
            decimal? d = i.Groups["d"].Success ? Num(i.Groups["d"]) : null;
            size = new TyreSize(text, TyreSizeForm.Inch, Num(i.Groups["w"]), null, d, "in", i.Groups["c"].Value, Num(i.Groups["rim"]));
            if (d is not null && d <= size.Width)
                problem = $"'{text}': an inch size is written overall diameter x section width, and the diameter must be larger.";
        }
        else
        {
            problem = $"'{text}' is not a size in the registry's notation, such as '265/35 R20', '165 R15', '27/65 R18', " +
                      "'20.0x7.0 D13' or '6.00 D13' (no parentheses, hyphens or ZR: ZR is the 'zr' flag; the load index and speed symbol go in 'service').";
            return null;
        }
        if (problem is null && size.Aspect is { } metricAspect && (metricAspect < MinAspect || metricAspect > MaxAspect))
            problem = $"'{text}': the aspect ratio must be between {MinAspect} and {MaxAspect}.";
        else if (problem is null && (size.RimIn < MinRimIn || size.RimIn > MaxRimIn))
            problem = $"'{text}': the rim diameter must be between {MinRimIn} and {MaxRimIn} inches.";
        else if (problem is null && size.Form != TyreSizeForm.Metric && size.SidewallPct is { } sidewallPct
                 && (sidewallPct < MinSidewallPct || sidewallPct > MaxSidewallPct))
            problem = $"'{text}': its numbers are not consistent (an overall diameter of {size.DiameterMm} mm on a {size.RimMm} mm " +
                      $"rim leaves a sidewall of {Math.Round(sidewallPct)} % of the {size.WidthMm} mm width); check the order and the units.";
        return problem is null ? size : null;
    }
}

/// <summary>A service description: load index and speed symbol, for example <c>94W</c> or <c>99Y</c>, with no parentheses.</summary>
public sealed partial record TyreService(string Text, int LoadIndex, string SpeedSymbol)
{
    [GeneratedRegex(@"\A(?<li>[1-9][0-9]{0,2})(?<ss>A[1-8]|[B-HJ-NP-WY])\z", RegexOptions.CultureInvariant)]
    private static partial Regex Form();

    public string Key => Text;

    public static TyreService? TryParse(string text, TyreSize size, out string? problem)
    {
        problem = null;
        if (size.Form == TyreSizeForm.Racing)
            problem = $"'{text}': racing sizes have no service description.";
        else if (Form().Match(text) is not { Success: true } m)
            problem = $"'{text}' is not a service description, such as '94W' or '99Y' (no parentheses).";
        else
            return new TyreService(text, int.Parse(m.Groups["li"].Value, CultureInfo.InvariantCulture), m.Groups["ss"].Value);
        return null;
    }
}
