namespace OrfVehicles.Tests;

public class TyreSizeTests
{
    // Sizes as makers print them (hyphens, parentheses and ZR already translated), with their normalised values.
    [Theory]
    [InlineData("265/35 R20", "metric", "radial", 265, 694, 35, 20, "s265/694 R20")]
    [InlineData("245/40 R18", "metric", "radial", 245, 653, 40, 18, "s245/653 R18")]
    [InlineData("215/70 R16.5", "metric", "radial", 215, 720, 70, 16.5, "s215/720 R16.5")]
    [InlineData("155/80 D13", "metric", "bias", 155, 578, 80, 13, "s155/578 D13")]
    [InlineData("155/80 B13", "metric", "bias-belted", 155, 578, 80, 13, "s155/578 B13")]
    [InlineData("310/690 R18", "racing", "radial", 310, 690, null, 18, "t310/690 R18")]   // Pirelli slick example, printed 310/690 - 18
    [InlineData("14/60 R14", "racing", "radial", 140, 600, null, 14, "t140/600 R14")]     // Michelin notation in cm, printed 14/60-14
    [InlineData("18/58 R15", "racing", "radial", 180, 580, null, 15, "t180/580 R15")]     // Michelin notation in cm, printed 18/58-15
    [InlineData("16/53 R13", "racing", "radial", 160, 530, null, 13, "t160/530 R13")]     // printed 16/53-13 (real tread about 200 mm)
    [InlineData("240/570 R13", "racing", "radial", 240, 570, null, 13, "t240/570 R13")]   // notation in mm, printed 240/570 R 13
    [InlineData("20.0x7.0 D13", "inch", "bias", 178, 508, null, 13, "n178/508 D13")]      // inch slick, printed 20.0x7.0-13
    [InlineData("22.0x8.0 D13", "inch", "bias", 203, 559, null, 13, "n203/559 D13")]
    [InlineData("33x12.50 R15", "inch", "radial", 318, 838, null, 15, "n318/838 R15")]
    public void Tamanos_validos_y_sus_valores_en_milimetros(string text, string form, string construction, int widthMm,
        int diameterMm, int? aspect, double rim, string key)
    {
        var size = TyreSize.TryParse(text, out var problem);
        Assert.Null(problem);
        Assert.NotNull(size);
        Assert.Equal((form, construction, widthMm, (int?)diameterMm, aspect, (decimal)rim, (decimal)rim * 25.4m, key),
            (size.Form.ToString().ToLowerInvariant(), size.ConstructionKind, size.WidthMm, size.DiameterMm, size.AspectPct,
             size.RimIn, size.RimMm, size.Key));
    }

    [Theory]
    [InlineData("6.00 D13", 152, "n152 D13")]   // classic inch size: width only
    [InlineData("5.50 D15", 140, "n140 D15")]
    [InlineData("165 R15", 165, "s165 R15")]    // metric without aspect ratio: the diameter is not given
    public void Tamano_sin_diametro(string text, int widthMm, string key)
    {
        var size = TyreSize.TryParse(text, out var problem)!;
        Assert.Null(problem);
        Assert.Equal((widthMm, (int?)null, key), (size.WidthMm, size.DiameterMm, size.Key));
    }

    [Theory]
    [InlineData("265/35 R20", "metric", 265, null, null)]
    [InlineData("27/65 R18", "racing", null, 270, null)]
    [InlineData("20.0x8.0 R13", "inch", null, null, 203)]
    public void Cada_forma_tiene_su_clase_de_anchura(string text, string form, int? section, int? tread, int? nominal)
    {
        var size = TyreSize.TryParse(text, out _)!;
        Assert.Equal((form, section, tread, nominal),
            (size.Form.ToString().ToLowerInvariant(), size.SectionWidthMm, size.TreadWidthMm, size.NominalWidthMm));
    }

    [Theory]
    [InlineData("27/68 R18", "270/680 R18")]
    [InlineData("14/60 R14", "140/600 R14")]
    [InlineData("20x8 R13", "20.0x8.0 R13")]
    public void Mismo_tamano_en_otra_notacion(string a, string b) =>
        Assert.Equal(TyreSize.TryParse(a, out _)!.Key, TyreSize.TryParse(b, out _)!.Key);

    [Fact]
    public void Anchuras_de_distinta_clase_no_se_comparan()
    {
        Assert.NotEqual(TyreSize.TryParse("203/508 R13", out _)!.Key, TyreSize.TryParse("20.0x8.0 R13", out _)!.Key);
        Assert.NotEqual(TyreSize.TryParse("203/55 R13", out _)!.Key[0], TyreSize.TryParse("203/508 R13", out _)!.Key[0]);
    }

    [Theory]
    [InlineData("155/80 D13")]
    [InlineData("155/80 B13")]
    public void Diagonal_y_radial_son_tamanos_distintos(string other) =>
        Assert.NotEqual(TyreSize.TryParse("155/80 R13", out _)!.Key, TyreSize.TryParse(other, out _)!.Key);

    [Theory]
    [InlineData("265/35 ZR20")]           // ZR is the 'zr' flag, not part of the text
    [InlineData("265/35R20")]             // no space after the aspect ratio
    [InlineData("265/35 R 20")]           // space between construction and rim
    [InlineData("265/35 r20")]            // lower case
    [InlineData("265/35 R20 99Y")]        // the service description goes in 'service'
    [InlineData("265/35 R20 (99Y)")]
    [InlineData("265/35 R20 XL")]
    [InlineData("P225/45 R17")]           // P and LT prefixes are not supported
    [InlineData("LT265/75 R16")]
    [InlineData("195/70 R15C")]
    [InlineData("265/35 R09")]            // rim below 10 inches
    [InlineData("265/35 R31")]            // rim above 30 inches
    [InlineData("265/15 R20")]            // aspect ratio below 20
    [InlineData("265/99 R20")]            // aspect ratio above 95
    [InlineData("27/68-18")]              // no hyphens
    [InlineData("20.0x8.0-13")]
    [InlineData("6.00-13")]
    [InlineData("27/68 ZR18")]            // racing: R or D
    [InlineData("68/27 R18")]             // racing: tread width first, then diameter
    [InlineData("27/48 R18")]             // racing: diameter barely above the rim
    [InlineData("27/680 R18")]            // racing: mixed units
    [InlineData("8.0x20.0 D13")]          // inch: overall diameter first, then width
    [InlineData("14.0x4.0 D13")]          // inch: diameter barely above the rim
    [InlineData("20.0X8.0 D13")]          // lower-case x
    [InlineData("6 D13")]                 // inch section width with two decimals
    [InlineData(" 265/35 R20")]
    [InlineData("265/35 R20\n")]
    [InlineData("")]
    public void Tamanos_no_validos(string text)
    {
        Assert.Null(TyreSize.TryParse(text, out var problem));
        Assert.False(string.IsNullOrEmpty(problem));
    }

    [Theory]
    [InlineData("265/35 R20", "99Y")]
    [InlineData("225/45 R17", "94W")]
    [InlineData("155/80 D13", "79A8")]
    [InlineData("33x12.50 R15", "108Q")]
    public void Descripciones_de_servicio_validas(string size, string text)
    {
        var service = TyreService.TryParse(text, TyreSize.TryParse(size, out _)!, out var problem);
        Assert.Null(problem);
        Assert.Equal(text, service!.Key);
    }

    [Theory]
    [InlineData("265/35 R20", "(99Y)")]  // no parentheses
    [InlineData("265/35 R20", "99X")]     // X is not a speed symbol
    [InlineData("265/35 R20", "099Y")]    // leading zero
    [InlineData("265/35 R20", "99Y XL")]  // XL is not part of it
    [InlineData("27/68 R18", "99Y")]      // racing sizes have none
    public void Descripciones_de_servicio_no_validas(string size, string text)
    {
        Assert.Null(TyreService.TryParse(text, TyreSize.TryParse(size, out _)!, out var problem));
        Assert.False(string.IsNullOrEmpty(problem));
    }
}
