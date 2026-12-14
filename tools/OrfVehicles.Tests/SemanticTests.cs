using System.Text.Json.Nodes;
using OpenRunFormat.Setup;

namespace OrfVehicles.Tests;

public class SemanticTests
{
    private static IReadOnlyList<Finding> Validate(params (string Path, string? Content)[] changes) =>
        RegistryValidator.Validate(TestRegistry.Create(changes));

    private static string ModelWith(Action<JsonObject> mutate) => TestRegistry.With(TestRegistry.Model, mutate);

    private static JsonObject Gen(JsonObject model, int index) =>
        model["variants"]![0]!["generations"]![index]!.AsObject();

    [Fact]
    public void Validador_rechaza_appliesTo_desconocido_e_ids_duplicados()
    {
        // A modification for a generation that is not in the registry.
        var unknown = Validate((TestRegistry.ModelModification, TestRegistry.With(TestRegistry.ModelModification,
            j => j["appliesTo"] = new JsonArray("example-make/example-model/base@gen9"))));
        var f = Assert.Single(unknown);
        Assert.Equal("unknown-applies-to", f.Code);
        Assert.Equal(TestRegistry.ModelModification, f.File);
        Assert.Equal("/appliesTo/0", f.Path);

        // Two model files with the same id.
        var copy = ModelWith(j =>
        {
            j["uid"] = "01a19c89-ee4a-7000-8000-000000000101";
            Gen(j, 0)["uid"] = "01a19c89-ee4a-7000-8000-000000000102";
            Gen(j, 1)["uid"] = "01a19c89-ee4a-7000-8000-000000000103";
            j.Remove("external");
        });
        var duplicate = Validate(("models/example-make/example-model-copy.json", copy));
        // The file read later is the one reported; both are in the message.
        var dup = Assert.Single(duplicate, x => x.Code == "duplicate-id" && x.Path == "/id");
        Assert.Contains("models/example-make/example-model", dup.ToString());
    }

    [Theory]
    [InlineData("values")]
    [InlineData("vehicle")]
    [InlineData("extensions")]
    public void Ficheros_del_registro_no_llevan_valores_vehiculo_ni_extensiones(string field)
    {
        JsonNode content = field == "extensions"
            ? new JsonObject { ["x-example"] = new JsonObject { ["owner"] = "someone" } }
            : new JsonObject { ["camber.fl"] = "-0.03" };
        foreach (var file in new[] { TestRegistry.GenericTemplate, TestRegistry.GenericModification })
        {
            var findings = Validate((file, TestRegistry.With(file, j => j[field] = content.DeepClone())));
            var f = Assert.Single(findings);
            Assert.Equal("registry-values", f.Code);
            Assert.Equal(file, f.File);
            Assert.Equal("/" + field, f.Path);
        }
    }

    private static JsonNode Desc(string type, string scope, string? unit = null, params string[] choices)
    {
        var d = new JsonObject { ["name"] = new JsonObject { ["en"] = "A" }, ["type"] = type, ["scope"] = scope };
        if (unit is not null) d["unit"] = unit;
        if (choices.Length > 0)
            d["choices"] = new JsonArray(choices.Select(c => (JsonNode)new JsonObject { ["id"] = c, ["name"] = new JsonObject { ["en"] = c } }).ToArray());
        return d;
    }

    public static TheoryData<string, string> DescripcionesEstandar() => new()
    {
        { "camber", Desc("text", "wheel").ToJsonString() },
        { "camber", Desc("decimal", "axle", "rad").ToJsonString() },
        { "camber", Desc("decimal", "wheel", "deg").ToJsonString() },
        { "camber", Desc("decimal", "wheel").ToJsonString() },
        { "damper_click_reference", Desc("choice", "single", null, "from_hard", "middle").ToJsonString() },
        { "tyres", Desc("text", "single", null, "a").ToJsonString() },
    };

    [Theory]
    [MemberData(nameof(DescripcionesEstandar))]
    public void Descripcion_de_clave_estandar_distinta_del_vocabulario(string key, string description)
    {
        var template = Validate((TestRegistry.GenericTemplate, TestRegistry.With(TestRegistry.GenericTemplate,
            j => j["parameters"]![key] = JsonNode.Parse(description))));
        var f = Assert.Single(template);
        Assert.Equal(("standard-description", $"/parameters/{key}"), (f.Code, f.Path));

        var mod = Validate((TestRegistry.GenericModification, TestRegistry.With(TestRegistry.GenericModification,
            j => j["operations"]![1] = new JsonObject { ["op"] = "add", ["key"] = key, ["description"] = JsonNode.Parse(description) })));
        Assert.Contains(mod, x => x.Code == "standard-description" && x.Path == "/operations/1/description");
    }

    [Fact]
    public void Descripcion_de_clave_estandar_igual_al_vocabulario_es_valida()
    {
        var findings = Validate((TestRegistry.GenericTemplate, TestRegistry.With(TestRegistry.GenericTemplate, j =>
        {
            j["parameters"]!["camber"] = Desc("decimal", "wheel", "rad");
            j["parameters"]!["damper_click_reference"] = Desc("choice", "single", null, "from_soft");
        })));
        Assert.Empty(findings);
    }

    [Fact]
    public void AppliesTo_de_una_plantilla_tambien_se_comprueba()
    {
        var findings = Validate((TestRegistry.ModelTemplate, TestRegistry.With(TestRegistry.ModelTemplate,
            j => j["appliesTo"] = new JsonArray("example-make/example-model"))));
        Assert.Contains(findings, f => f.Code == "unknown-applies-to" && f.File == TestRegistry.ModelTemplate);
    }

    [Fact]
    public void Generacion_repetida_en_un_modelo_es_id_duplicado()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => Gen(j, 1)["id"] = "gen1")));
        Assert.Contains(findings, f => f.Code == "duplicate-id" && f.Path == "/variants/0/generations/1/id");
    }

    [Fact]
    public void Plantilla_y_modificacion_con_el_mismo_id()
    {
        var findings = Validate(("modifications/generic-basic.runsetup",
            TestRegistry.With(TestRegistry.GenericModification, j => j["id"] = "generic-basic")));
        var f = Assert.Single(findings, x => x.Code == "duplicate-id");
        Assert.Contains("modifications/generic-basic.runsetup", f.ToString());
        Assert.Contains("templates/generic-basic.runsetup", f.ToString());
    }

    [Fact]
    public void Uid_repetido()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => Gen(j, 1)["uid"] = Gen(j, 0)["uid"]!.GetValue<string>())));
        Assert.Contains(findings, f => f.Code == "duplicate-uid" && f.Path == "/variants/0/generations/1/uid");
    }

    [Fact]
    public void Uid_que_no_es_version_7()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => j["uid"] = "01a19c89-ee4a-4000-8000-000000000001")));
        Assert.Contains(findings, f => f.Code == "uid-not-v7" && f.Path == "/uid");
    }

    [Fact]
    public void Generacion_con_plantilla_inexistente()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => Gen(j, 1)["template"] = "no-such-template")));
        var f = Assert.Single(findings);
        Assert.Equal("unknown-template", f.Code);
        Assert.Equal("/variants/0/generations/1/template", f.Path);
    }

    [Fact]
    public void Generacion_que_apunta_a_una_modificacion()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => Gen(j, 1)["template"] = "mod-example-coilover")));
        Assert.Contains(findings, f => f.Code == "unknown-template");
    }

    [Fact]
    public void Sistema_externo_desconocido()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => j["external"]![0]!["system"] = "elsewhere")));
        Assert.Contains(findings, f => f.Code == "system-unknown" && f.Path == "/external/0/system");
    }

    [Fact]
    public void Id_externo_con_formato_incorrecto()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => j["make"]!["external"]![0]!["id"] = "Q0")));
        Assert.Contains(findings, f => f.Code == "external-pattern" && f.Path == "/make/external/0/id");
    }

    [Fact]
    public void Id_externo_repetido_entre_modelos()
    {
        var other = ModelWith(j =>
        {
            j["id"] = "example-make/other-model";
            j["uid"] = "01a19c89-ee4a-7000-8000-000000000201";
            Gen(j, 0)["uid"] = "01a19c89-ee4a-7000-8000-000000000202";
            Gen(j, 1)["uid"] = "01a19c89-ee4a-7000-8000-000000000203";
        });
        var findings = Validate(("models/example-make/other-model.json", other));
        Assert.Contains(findings, f => f.Code == "duplicate-external" && f.File == "models/example-make/other-model.json" && f.Path == "/external/0");
        // The make is shared: repeating its external id in another model is expected.
        Assert.DoesNotContain(findings, f => f.Path.StartsWith("/make", StringComparison.Ordinal));
    }

    [Fact]
    public void Misma_marca_con_otro_nombre()
    {
        var other = ModelWith(j =>
        {
            j["id"] = "example-make/other-model";
            j["uid"] = "01a19c89-ee4a-7000-8000-000000000201";
            Gen(j, 0)["uid"] = "01a19c89-ee4a-7000-8000-000000000202";
            Gen(j, 1)["uid"] = "01a19c89-ee4a-7000-8000-000000000203";
            j.Remove("external");
            j["make"]!["name"] = "Example Motors";
        });
        var findings = Validate(("models/example-make/other-model.json", other));
        Assert.Contains(findings, f => f.Code == "make-mismatch" && f.File == "models/example-make/other-model.json" && f.Path == "/make");
    }

    [Fact]
    public void Anos_invertidos()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => Gen(j, 0)["years"] = new JsonObject { ["from"] = 2022, ["to"] = 2018 })));
        Assert.Contains(findings, f => f.Code == "years" && f.Path == "/variants/0/generations/0/years/to");
    }

    private const string Stock0 = "/variants/0/generations/0/stock";

    private static IReadOnlyList<Finding> ValidateStock(Action<JsonObject> mutate) =>
        Validate((TestRegistry.Model, ModelWith(j => mutate(Gen(j, 0)["stock"]!.AsObject()))));

    // Wheel checks on their own: the fixture's tyres fit only its 17-inch wheels.
    private static IReadOnlyList<Finding> ValidateWheels(Action<JsonObject> mutate) =>
        ValidateStock(s =>
        {
            s.Remove("tyres");
            mutate(s);
        });

    [Fact]
    public void Diametros_delantero_y_trasero_distintos_son_validos() =>
        Assert.Empty(ValidateWheels(s =>
        {
            s.Remove("wheelDiameterIn");
            s["wheelDiameterFrontIn"] = 20;
            s["wheelDiameterRearIn"] = 21;
        }));

    [Theory]
    [InlineData("wheelDiameterFrontIn")]
    [InlineData("wheelDiameterRearIn")]
    public void Diametro_por_eje_junto_al_comun(string field)
    {
        var f = Assert.Single(ValidateWheels(s => s[field] = 18));
        Assert.Equal("wheel-diameter", f.Code);
        Assert.Equal($"{Stock0}/{field}", f.Path);
    }

    [Theory]
    [InlineData("wheelDiameterFrontIn")]
    [InlineData("wheelDiameterRearIn")]
    public void Diametro_de_un_solo_eje(string field)
    {
        var f = Assert.Single(ValidateWheels(s =>
        {
            s.Remove("wheelDiameterIn");
            s[field] = 18;
        }));
        Assert.Equal("wheel-diameter", f.Code);
        Assert.Equal($"{Stock0}/{field}", f.Path);
    }

    [Fact]
    public void Diametros_por_eje_iguales_usan_el_comun()
    {
        var f = Assert.Single(ValidateWheels(s =>
        {
            s.Remove("wheelDiameterIn");
            s["wheelDiameterFrontIn"] = 19;
            s["wheelDiameterRearIn"] = 19;
        }));
        Assert.Equal("wheel-diameter", f.Code);
        Assert.Equal($"{Stock0}/wheelDiameterRearIn", f.Path);
    }

    [Theory]
    [InlineData("bolts")]
    [InlineData("nuts")]
    public void Tornillos_o_tuercas_con_patron(string fastening) =>
        Assert.Empty(ValidateStock(s =>
        {
            s["wheelFastening"] = fastening;
            s["wheelTorqueNm"] = 120;
        }));

    [Fact]
    public void Tuerca_central_sin_patron_es_valida() =>
        Assert.Empty(ValidateStock(s =>
        {
            s.Remove("boltPattern");
            s["wheelFastening"] = "centre-lock";
            s["wheelTorqueNm"] = 600;
        }));

    [Fact]
    public void Tuerca_central_con_patron()
    {
        var f = Assert.Single(ValidateStock(s => s["wheelFastening"] = "centre-lock"));
        Assert.Equal("wheel-fastening", f.Code);
        Assert.Equal($"{Stock0}/boltPattern", f.Path);
    }

    [Fact]
    public void Tuerca_central_con_diametro_de_buje_es_valida() =>
        Assert.Empty(ValidateStock(s =>
        {
            s.Remove("boltPattern");
            s["wheelFastening"] = "centre-lock";
        }));

    private static JsonObject Fit(string size, string? model = null, string? homologation = null, string? service = null)
    {
        var o = new JsonObject { ["size"] = size };
        if (service is not null) o["service"] = service;
        if (model is not null) o["model"] = model;
        if (homologation is not null) o["homologation"] = homologation;
        return o;
    }

    private static void Staggered(JsonObject s)
    {
        s.Remove("wheelDiameterIn");
        s.Remove("tyres");
        s["wheelDiameterFrontIn"] = 20;
        s["wheelDiameterRearIn"] = 21;
    }

    [Fact]
    public void Neumaticos_por_eje_con_llantas_distintas_son_validos() =>
        Assert.Empty(ValidateStock(s =>
        {
            Staggered(s);
            s["tyresFront"] = new JsonArray(Fit("265/35 R20", "example-make/example-tyre", "N0", "99Y"));
            s["tyresRear"] = new JsonArray(Fit("325/30 R21", service: "108Y"));
        }));

    [Fact]
    public void Neumaticos_por_eje_con_la_misma_llanta_son_validos() =>
        Assert.Empty(ValidateStock(s =>
        {
            s.Remove("tyres");
            s["tyresFront"] = new JsonArray(Fit("225/45 R17"));
            s["tyresRear"] = new JsonArray(Fit("255/40 R17"));
        }));

    [Theory]
    [InlineData("tyresFront")]
    [InlineData("tyresRear")]
    public void Neumaticos_por_eje_junto_a_los_comunes(string field)
    {
        var f = Assert.Single(ValidateStock(s =>
        {
            s["tyresFront"] = new JsonArray(Fit("225/45 R17"));
            s["tyresRear"] = new JsonArray(Fit("255/40 R17"));
            if (field == "tyresFront") s.Remove("tyresRear"); else s.Remove("tyresFront");
        }));
        Assert.Equal(("tyre-fitment", $"{Stock0}/{field}"), (f.Code, f.Path));
    }

    [Theory]
    [InlineData("tyresFront")]
    [InlineData("tyresRear")]
    public void Neumaticos_de_un_solo_eje(string field)
    {
        var f = Assert.Single(ValidateStock(s =>
        {
            s.Remove("tyres");
            s[field] = new JsonArray(Fit("225/45 R17"));
        }));
        Assert.Equal(("tyre-fitment", $"{Stock0}/{field}"), (f.Code, f.Path));
    }

    [Fact]
    public void Neumaticos_por_eje_iguales_usan_los_comunes()
    {
        var f = Assert.Single(ValidateStock(s =>
        {
            s.Remove("tyres");
            s["tyresFront"] = new JsonArray(Fit("225/45 R17", "example-make/example-tyre"));
            s["tyresRear"] = new JsonArray(Fit("225/45 R17", "example-make/example-tyre"));
        }));
        Assert.Equal(("tyre-fitment", $"{Stock0}/tyresRear"), (f.Code, f.Path));
    }

    [Theory]
    [InlineData("225/45R17 XL")]
    [InlineData("225/45 R17 94W")]   // the service description goes in 'service'
    [InlineData("225/45 ZR17")]      // ZR is the 'zr' flag
    public void Tamano_de_neumatico_no_normalizado_es_hallazgo_de_esquema(string size) =>
        Assert.Contains(ValidateStock(s => s["tyres"]!.AsArray().Add(Fit(size))),
            f => f.Code == "schema" && f.Path.StartsWith($"{Stock0}/tyres/2", StringComparison.Ordinal));

    [Theory]
    [InlineData("(94W)")]
    [InlineData("94W XL")]
    public void Servicio_mal_escrito_es_hallazgo_de_esquema(string service) =>
        Assert.Contains(ValidateStock(s => s["tyres"]!.AsArray().Add(Fit("225/45 R17", service: service))),
            f => f.Code == "schema" && f.Path.StartsWith($"{Stock0}/tyres/2", StringComparison.Ordinal));

    [Fact]
    public void Zr_solo_en_tamanos_radiales()
    {
        var f = Assert.Single(ValidateStock(s =>
        {
            var e = Fit("225/45 D17");
            e["zr"] = true;
            s["tyres"]!.AsArray().Add(e);
        }));
        Assert.Equal(("tyre-size", $"{Stock0}/tyres/2/zr"), (f.Code, f.Path));
    }

    [Fact]
    public void Above300_con_zr_y_servicio_y() =>
        Assert.Empty(ValidateStock(s =>
        {
            var e = Fit("225/45 R17", service: "94Y");
            e["zr"] = true;
            e["above300"] = true;
            s["tyres"]!.AsArray().Add(e);
        }));

    [Theory]
    [InlineData(true, "94W")]
    [InlineData(false, "94Y")]
    [InlineData(true, null)]
    public void Above300_necesita_zr_y_servicio_y(bool zr, string? service)
    {
        var f = Assert.Single(ValidateStock(s =>
        {
            var e = Fit("225/45 R17", service: service);
            if (zr) e["zr"] = true;
            e["above300"] = true;
            s["tyres"]!.AsArray().Add(e);
        }));
        Assert.Equal(("tyre-size", $"{Stock0}/tyres/2/above300"), (f.Code, f.Path));
    }

    [Fact]
    public void Tamano_sin_servicio_enlaza_con_el_tamano_del_modelo() =>
        Assert.Empty(ValidateStock(s => s["tyres"]![1]!["model"] = "example-make/example-tyre"));

    [Fact]
    public void Tamano_que_el_modelo_no_lista()
    {
        var f = Assert.Single(ValidateStock(s =>
        {
            Staggered(s);
            s["tyresFront"] = new JsonArray(Fit("245/35 R20", "example-make/example-tyre"));
            s["tyresRear"] = new JsonArray(Fit("325/30 R21"));
        }));
        Assert.Equal(("tyre-size-unlisted", $"{Stock0}/tyresFront/0/size"), (f.Code, f.Path));
    }

    [Fact]
    public void Servicio_que_el_modelo_no_lista()
    {
        var f = Assert.Single(ValidateStock(s => s["tyres"]![0]!["service"] = "97W"));
        Assert.Equal(("tyre-size-unlisted", $"{Stock0}/tyres/0/service"), (f.Code, f.Path));
    }

    [Theory]
    [InlineData("99Y")]
    [InlineData("95Y")]
    public void Servicio_listado_por_el_modelo(string service) =>
        Assert.Empty(ValidateStock(s =>
        {
            Staggered(s);
            s["tyresFront"] = new JsonArray(Fit("265/35 R20", "example-make/example-tyre", service: service));
            s["tyresRear"] = new JsonArray(Fit("325/30 R21"));
        }));

    [Fact]
    public void Neumatico_repetido()
    {
        var f = Assert.Single(ValidateStock(s => s["tyres"]!.AsArray().Add(Fit("225/45 R17"))));
        Assert.Equal(("tyre-fitment", $"{Stock0}/tyres/2"), (f.Code, f.Path));
    }

    [Fact]
    public void Llanta_del_neumatico_distinta_de_la_de_serie()
    {
        var f = Assert.Single(ValidateStock(s => s["tyres"]!.AsArray().Add(Fit("225/40 R18"))));
        Assert.Equal(("tyre-fitment", $"{Stock0}/tyres/2/size"), (f.Code, f.Path));
        Assert.Contains("wheelDiameterIn", f.Message);
    }

    [Theory]
    [InlineData("tyresFront", "325/30 R21")]
    [InlineData("tyresRear", "265/35 R20")]
    public void Llanta_del_eje_equivocado(string field, string size)
    {
        var findings = ValidateStock(s =>
        {
            Staggered(s);
            s["tyresFront"] = new JsonArray(Fit("265/35 R20"));
            s["tyresRear"] = new JsonArray(Fit("325/30 R21"));
            s[field]!.AsArray().Add(Fit(size));
        });
        var f = Assert.Single(findings);
        Assert.Equal(("tyre-fitment", $"{Stock0}/{field}/1/size"), (f.Code, f.Path));
    }

    [Fact]
    public void Neumaticos_comunes_con_llantas_distintas()
    {
        var findings = ValidateStock(s =>
        {
            Staggered(s);
            s["tyres"] = new JsonArray(Fit("265/35 R20"));
        });
        Assert.Contains(findings, f => f.Code == "tyre-fitment" && f.Path == $"{Stock0}/tyres/0/size");
    }

    [Fact]
    public void Modelo_de_neumatico_desconocido()
    {
        var f = Assert.Single(ValidateStock(s => s["tyres"]![1]!["model"] = "example-make/no-such-tyre"));
        Assert.Equal(("unknown-tyre-model", $"{Stock0}/tyres/1/model"), (f.Code, f.Path));
    }

    [Fact]
    public void Sin_copia_del_indice_de_neumaticos()
    {
        var findings = Validate(("vendor/tyres-index.json", null));
        var f = Assert.Single(findings);
        Assert.Equal(("tyres-index", "vendor/tyres-index.json"), (f.Code, f.File));
    }

    [Theory]
    [InlineData("{ \"version\": 2, \"models\": [] }")]
    [InlineData("{ \"version\": 3, \"models\": [{ \"id\": \"example-make/example-tyre\" }] }")]
    [InlineData("{ \"version\": 1 }")]
    [InlineData("[")]
    public void Copia_del_indice_de_neumaticos_ilegible(string content) =>
        Assert.Contains(Validate(("vendor/tyres-index.json", content)), f => f.Code == "tyres-index");

    [Fact]
    public void Sin_modelos_de_neumatico_no_hace_falta_la_copia() =>
        Assert.Empty(Validate(("vendor/tyres-index.json", null),
            (TestRegistry.Model, ModelWith(j => Gen(j, 0)["stock"]!["tyres"]![0]!.AsObject().Remove("model")))));

    [Fact]
    public void Procedencia_oficial_sin_fuente()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j =>
        {
            var p = j["provenance"]![0]!.AsObject();
            p.Remove("source");
            p.Remove("url");
        })));
        Assert.Contains(findings, f => f.Code == "provenance" && f.Path == "/provenance/0");
    }

    [Fact]
    public void Procedencia_con_licencia_incompatible()
    {
        var findings = Validate((TestRegistry.Model, ModelWith(j => j["provenance"]![1]!["licence"] = "CC-BY-NC-4.0")));
        Assert.Contains(findings, f => f.Code == "provenance" && f.Path == "/provenance/1/licence");
    }

    [Fact]
    public void Composicion_que_falla_es_hallazgo()
    {
        var root = TestRegistry.Create();
        var findings = new List<Finding>();
        var setups = RegistryLoader.LoadSetups(root, findings);
        SemanticChecks.CheckComposition(setups, findings, (_, _) => throw new InvalidOperationException("boom"));
        Assert.Contains(findings, f => f.Code == "compose-failed" && f.File == TestRegistry.GenericModification);
        Assert.Contains(findings, f => f.Code == "compose-failed" && f.File == TestRegistry.ModelModification);
    }

    [Fact]
    public void Composicion_empareja_genericas_con_todas_y_especificas_solo_con_las_suyas()
    {
        var root = TestRegistry.Create();
        var setups = RegistryLoader.LoadSetups(root, []);
        var pairs = new List<(string, string)>();
        SemanticChecks.CheckComposition(setups, [], (t, m) =>
        {
            pairs.Add((t.Id!, string.Join(",", m.Select(x => x.Id))));
            return RunSetupComposer.Compose(t, m);
        });
        Assert.Equal(
            [
                ("example-model-gen1", ""),
                ("example-model-gen1", "mod-example-coilover"),
                ("example-model-gen1", "mod-example-wing"),
                ("generic-basic", ""),
                ("generic-basic", "mod-example-coilover"),
            ],
            pairs.Order());
    }
}
