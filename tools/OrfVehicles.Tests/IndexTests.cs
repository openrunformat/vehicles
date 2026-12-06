using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace OrfVehicles.Tests;

public class IndexTests
{
    private static readonly DateTimeOffset GeneratedAt = new(2026, 11, 7, 10, 0, 0, TimeSpan.Zero);

    // The schema registers its $id globally: build it once.
    private static readonly Lazy<JsonSchema> IndexSchema = new(() =>
        JsonSchema.FromText(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "index.schema.json"))));

    private static string Golden => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "expected-index.json"));

    [Fact]
    public void Indice_coincide_con_el_esperado()
    {
        var index = IndexBuilder.Build(TestRegistry.Create(), GeneratedAt);
        Assert.Equal(Golden, index);

        var schema = IndexSchema.Value;
        using var doc = JsonDocument.Parse(index);
        Assert.True(schema.Evaluate(doc.RootElement).IsValid);
    }

    [Fact]
    public void Indice_lleva_diametros_por_eje_y_fijacion()
    {
        var model = TestRegistry.With(TestRegistry.Model, j =>
        {
            var stock = j["variants"]![0]!["generations"]![0]!["stock"]!.AsObject();
            stock.Remove("boltPattern");
            stock.Remove("wheelDiameterIn");
            stock.Remove("tyres");
            stock["wheelDiameterFrontIn"] = 20;
            stock["wheelDiameterRearIn"] = 21;
            stock["wheelFastening"] = "centre-lock";
            stock["wheelTorqueNm"] = 600;
        });
        var text = IndexBuilder.Build(TestRegistry.Create((TestRegistry.Model, model)), GeneratedAt);
        var stock = JsonNode.Parse(text)!["models"]![0]!["variants"]![0]!["generations"]![0]!["stock"]!;
        Assert.Equal(20, stock["wheelDiameterFrontIn"]!.GetValue<int>());
        Assert.Equal(21, stock["wheelDiameterRearIn"]!.GetValue<int>());
        Assert.Equal("centre-lock", stock["wheelFastening"]!.GetValue<string>());
        Assert.Equal(600, stock["wheelTorqueNm"]!.GetValue<int>());

        var schema = IndexSchema.Value;
        using var doc = JsonDocument.Parse(text);
        Assert.True(schema.Evaluate(doc.RootElement).IsValid);
    }

    [Fact]
    public void Indice_lleva_los_neumaticos_de_serie()
    {
        var gen = JsonNode.Parse(IndexBuilder.Build(TestRegistry.Create(), GeneratedAt))!["models"]![0]!["variants"]![0]!["generations"]![0]!;
        var tyres = gen["stock"]!["tyres"]!.AsArray();
        Assert.Equal(2, tyres.Count);
        Assert.Equal("example-make/example-tyre", tyres[0]!["model"]!.GetValue<string>());
        Assert.Equal("N0", tyres[0]!["homologation"]!.GetValue<string>());
        Assert.Equal("94W", tyres[0]!["service"]!.GetValue<string>());
        Assert.Null(tyres[1]!["model"]);
    }

    [Fact]
    public void Generar_dos_veces_da_los_mismos_bytes()
    {
        var root = TestRegistry.Create();
        Assert.Equal(IndexBuilder.Build(root, GeneratedAt), IndexBuilder.Build(root, GeneratedAt));
    }

    [Fact]
    public void Ficheros_con_crlf_dan_el_mismo_indice()
    {
        var root = TestRegistry.Create();
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            File.WriteAllText(file, File.ReadAllText(file).Replace("\r\n", "\n").Replace("\n", "\r\n"));
        Assert.Equal(Golden, IndexBuilder.Build(root, GeneratedAt));
    }

    [Fact]
    public void Indice_con_lf_y_salto_final()
    {
        var index = IndexBuilder.Build(TestRegistry.Create(), GeneratedAt);
        Assert.DoesNotContain("\r", index);
        Assert.EndsWith("}\n", index);
    }

    [Fact]
    public void Indice_sin_detalles_de_procedencia()
    {
        var index = IndexBuilder.Build(TestRegistry.Create(), GeneratedAt);
        Assert.DoesNotContain("contributor", index);
        Assert.DoesNotContain("provenance", index);
    }

    [Fact]
    public void Plantillas_y_modificaciones_van_enteras()
    {
        var index = JsonNode.Parse(IndexBuilder.Build(TestRegistry.Create(), GeneratedAt))!;
        var template = index["templates"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == "generic-basic")!;
        Assert.True(JsonNode.DeepEquals(TestRegistry.Load(TestRegistry.GenericTemplate), template["file"]));
        var modification = index["modifications"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == "mod-example-wing")!;
        Assert.True(JsonNode.DeepEquals(TestRegistry.Load(TestRegistry.ModelModification), modification["file"]));
        Assert.Equal(TestRegistry.Gen1, modification["appliesTo"]![0]!.GetValue<string>());
    }

    [Fact]
    public void Generacion_lleva_su_id_completo()
    {
        var index = JsonNode.Parse(IndexBuilder.Build(TestRegistry.Create(), GeneratedAt))!;
        var gen = index["models"]![0]!["variants"]![0]!["generations"]![0]!;
        Assert.Equal(TestRegistry.Gen1, gen["fullId"]!.GetValue<string>());
    }

    [Fact]
    public void Fecha_de_generacion_en_utc_sin_fraccion()
    {
        var index = IndexBuilder.Build(TestRegistry.Create(), new DateTimeOffset(2026, 11, 7, 11, 0, 0, 123, TimeSpan.FromHours(1)));
        Assert.Contains("\"generatedAt\": \"2026-11-07T10:00:00Z\"", index);
    }

    [Fact]
    public void Registro_invalido_no_se_indexa()
    {
        var root = TestRegistry.Create((TestRegistry.Model, TestRegistry.With(TestRegistry.Model, j => j["uid"] = "nope")));
        Assert.Throws<InvalidOperationException>(() => IndexBuilder.Build(root, GeneratedAt));
    }

    [Fact]
    public void Registro_vacio_da_listas_vacias()
    {
        var index = JsonNode.Parse(IndexBuilder.Build(TestRegistry.CreateEmpty(), GeneratedAt))!;
        Assert.Empty(index["models"]!.AsArray());
        Assert.Empty(index["templates"]!.AsArray());
        Assert.Empty(index["modifications"]!.AsArray());
    }
}
