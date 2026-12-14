using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenRunFormat.Setup;

namespace OrfVehicles;

/// <summary>Checks that need more than the JSON schema (run only on files that passed the schema or the library).</summary>
internal static partial class SemanticChecks
{
    private static readonly string[] AllowedLicences = ["CC0-1.0", "CC-BY-4.0"];

    public sealed record ExternalSystem(string Id, Regex Pattern);

    public static readonly Func<RunSetup, IReadOnlyList<RunSetup>, ComposedSetup> DefaultCompose =
        (template, modifications) => RunSetupComposer.Compose(template, modifications);

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SetupIdPattern();

    public const int MaxSetupIdLength = 64;

    /// <summary>The id of a generation: <c>&lt;make&gt;/&lt;model&gt;/&lt;variant&gt;@&lt;generation&gt;</c>.</summary>
    public static string GenerationId(string modelId, string variantId, string generationId) =>
        $"{modelId}/{variantId}@{generationId}";

    /// <summary>
    /// Reads schema/systems.json (the registry's own, or the tool's copy). Returns null and adds a "systems" finding
    /// when the file cannot be used; external system checks are then skipped.
    /// </summary>
    public static IReadOnlyDictionary<string, ExternalSystem>? LoadSystems(string root, List<Finding> findings)
    {
        var path = Path.Combine(root, "schema", "systems.json");
        if (!File.Exists(path))
            path = Path.Combine(AppContext.BaseDirectory, "schema", "systems.json");
        try
        {
            var json = JsonNode.Parse(File.ReadAllText(path), documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false })!;
            var result = new Dictionary<string, ExternalSystem>(StringComparer.Ordinal);
            foreach (var s in json["systems"]!.AsArray())
            {
                var id = s!["id"]!.GetValue<string>();
                var pattern = new Regex(s["pattern"]!.GetValue<string>(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                if (!result.TryAdd(id, new ExternalSystem(id, pattern)))
                    throw new FormatException($"System '{id}' is listed twice.");
            }
            return result;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException or ArgumentException
                                       or InvalidOperationException or NullReferenceException)
        {
            findings.Add(new Finding("schema/systems.json", "", "systems", $"Cannot read the list of external id systems: {ex.Message}"));
            return null;
        }
    }

    /// <summary>Checks inside one model file.</summary>
    public static void CheckModel(ModelFile file, IReadOnlyDictionary<string, ExternalSystem>? systems, List<Finding> findings)
    {
        var j = file.Json;
        void Add(string path, string code, string message) => findings.Add(new Finding(file.RelativePath, path, code, message));

        var id = Str(j, "id")!;
        var slash = id.IndexOf('/');
        var idMake = id[..slash];
        var idModel = id[(slash + 1)..];
        if (file.RelativePath != $"{RegistryLoader.ModelsFolder}/{idMake}/{idModel}.json")
            Add("/id", "file-name", $"Model '{id}' must be stored as models/{idMake}/{idModel}.json.");
        var make = j["make"]!.AsObject();
        if (Str(make, "id") != idMake)
            Add("/make/id", "make-mismatch", $"Make '{Str(make, "id")}' must match the id prefix '{idMake}'.");

        CheckUid(j, "/uid", Add);

        var variantIds = new HashSet<string>(StringComparer.Ordinal);
        var variants = Arr(j, "variants");
        for (int vi = 0; vi < variants.Count; vi++)
        {
            var variant = variants[vi]!.AsObject();
            var vp = $"/variants/{vi}";
            if (!variantIds.Add(Str(variant, "id")!))
                Add($"{vp}/id", "duplicate-id", $"Variant '{Str(variant, "id")}' appears more than once in this model.");
            var generations = Arr(variant, "generations");
            for (int gi = 0; gi < generations.Count; gi++)
            {
                var gen = generations[gi]!.AsObject();
                var gp = $"{vp}/generations/{gi}";
                CheckUid(gen, $"{gp}/uid", Add);
                var years = gen["years"]!.AsObject();
                if (years["to"] is { } to && to.GetValue<double>() < years["from"]!.GetValue<double>())
                    Add($"{gp}/years/to", "years", "'to' must not be before 'from'.");
                if (gen["stock"] is JsonObject stock)
                {
                    CheckWheels(stock, $"{gp}/stock", Add);
                    CheckTyres(stock, $"{gp}/stock", Add);
                }
                var modes = gen["stock"]?["driveModes"] as JsonArray ?? [];
                var modeIds = new HashSet<string>(StringComparer.Ordinal);
                for (int mi = 0; mi < modes.Count; mi++)
                    if (!modeIds.Add(Str(modes[mi]!.AsObject(), "id")!))
                        Add($"{gp}/stock/driveModes/{mi}/id", "duplicate-id", $"Drive mode '{Str(modes[mi]!.AsObject(), "id")}' appears more than once.");
            }
        }

        CheckExternal(Arr(make, "external"), "/make/external", systems, Add);
        CheckExternal(Arr(j, "external"), "/external", systems, Add);
        CheckProvenance(j, Add);
    }

    /// <summary>
    /// Wheel facts the schema cannot tie together: one diameter for both axles or one per axle, and no bolt pattern on
    /// centre-lock wheels.
    /// </summary>
    private static void CheckWheels(JsonObject stock, string sp, Action<string, string, string> add)
    {
        var both = stock["wheelDiameterIn"] is not null;
        var front = stock["wheelDiameterFrontIn"];
        var rear = stock["wheelDiameterRearIn"];
        if (both && (front is not null || rear is not null))
            add(front is not null ? $"{sp}/wheelDiameterFrontIn" : $"{sp}/wheelDiameterRearIn", "wheel-diameter",
                "Use either 'wheelDiameterIn' (same diameter on both axles) or 'wheelDiameterFrontIn' and 'wheelDiameterRearIn', not both.");
        else if (front is null != rear is null)
            add(front is null ? $"{sp}/wheelDiameterRearIn" : $"{sp}/wheelDiameterFrontIn", "wheel-diameter",
                "'wheelDiameterFrontIn' and 'wheelDiameterRearIn' go together; give both or neither.");
        else if (front is not null && front.GetValue<double>() == rear!.GetValue<double>())
            add($"{sp}/wheelDiameterRearIn", "wheel-diameter",
                "Front and rear diameters are equal; use 'wheelDiameterIn' instead.");

        if (Str(stock, "wheelFastening") == "centre-lock" && stock["boltPattern"] is not null)
            add($"{sp}/boltPattern", "wheel-fastening", "Centre-lock wheels have no bolt pattern; remove 'boltPattern'.");
    }

    /// <summary>The stock tyre fields: one list for both axles or one per axle.</summary>
    internal static readonly string[] TyreFields = ["tyres", "tyresFront", "tyresRear"];

    /// <summary>
    /// Tyre facts the schema cannot tie together: one list for both axles or one per axle (never both, never one axle
    /// alone, never two equal lists), normalised sizes, no repeated entries, and rims that fit the stock wheels.
    /// </summary>
    private static void CheckTyres(JsonObject stock, string sp, Action<string, string, string> add)
    {
        var both = stock["tyres"];
        var front = stock["tyresFront"];
        var rear = stock["tyresRear"];
        if (both is not null && (front is not null || rear is not null))
            add(front is not null ? $"{sp}/tyresFront" : $"{sp}/tyresRear", "tyre-fitment",
                "Use either 'tyres' (same tyres on both axles) or 'tyresFront' and 'tyresRear', not both.");
        else if (front is null != rear is null)
            add(front is null ? $"{sp}/tyresRear" : $"{sp}/tyresFront", "tyre-fitment",
                "'tyresFront' and 'tyresRear' go together; give both or neither.");
        else if (front is not null && JsonNode.DeepEquals(front, rear))
            add($"{sp}/tyresRear", "tyre-fitment", "Front and rear tyres are the same; use 'tyres' instead.");

        double? Diameter(string field) => stock[field]?.GetValue<double>();
        var diameters = new Dictionary<string, (string Field, double? Value)[]>
        {
            ["tyres"] = [("wheelDiameterIn", Diameter("wheelDiameterIn")), ("wheelDiameterFrontIn", Diameter("wheelDiameterFrontIn")), ("wheelDiameterRearIn", Diameter("wheelDiameterRearIn"))],
            ["tyresFront"] = [("wheelDiameterIn", Diameter("wheelDiameterIn")), ("wheelDiameterFrontIn", Diameter("wheelDiameterFrontIn"))],
            ["tyresRear"] = [("wheelDiameterIn", Diameter("wheelDiameterIn")), ("wheelDiameterRearIn", Diameter("wheelDiameterRearIn"))],
        };

        foreach (var field in TyreFields)
        {
            if (stock[field] is not JsonArray list)
                continue;
            var seen = new List<JsonNode>();
            for (int i = 0; i < list.Count; i++)
            {
                var entry = list[i]!;
                var ep = $"{sp}/{field}/{i}";
                if (seen.Any(e => JsonNode.DeepEquals(e, entry)))
                    add(ep, "tyre-fitment", "This tyre is listed more than once.");
                seen.Add(entry);
                var text = entry["size"]!.GetValue<string>();
                if (TyreSize.TryParse(text, out var problem) is not { } size)
                {
                    add($"{ep}/size", "tyre-size", problem!);
                    continue;
                }
                if (entry["service"]?.GetValue<string>() is { } st && TyreService.TryParse(st, size, out var serviceProblem) is null)
                    add($"{ep}/service", "tyre-size", serviceProblem!);
                if (entry["zr"] is not null && !(size.Form == TyreSizeForm.Metric && size.Construction == "R" && size.Aspect is not null))
                    add($"{ep}/zr", "tyre-size", $"'zr' applies only to metric radial sizes with an aspect ratio, not to '{text}'.");
                if (entry["above300"] is not null && (entry["zr"] is null || entry["service"]?.GetValue<string>() is not { } s300
                        || TyreService.TryParse(s300, size, out _)?.SpeedSymbol != "Y"))
                    add($"{ep}/above300", "tyre-size", "'above300' needs 'zr' and a service description with speed symbol Y.");
                foreach (var (wheelField, diameter) in diameters[field])
                    if (diameter is { } d && (double)size.RimIn != d)
                    {
                        add($"{ep}/size", "tyre-fitment", $"'{text}' is for {size.RimIn}-inch rims, but '{wheelField}' is {d}.");
                        break;
                    }
            }
        }
    }

    /// <summary>
    /// Checks that every tyre model named by a stock fitment is in the tyre registry, as listed by the pinned copy of
    /// its index in <c>vendor/tyres-index.json</c>, and that the model lists the fitment's size (the same key: the
    /// same size, even in another notation) and,
    /// when both give one, its service description. The copy is read only when some fitment
    /// names a model.
    /// </summary>
    public static void CheckTyreModels(string root, IReadOnlyList<ModelFile> models, List<Finding> findings)
    {
        var refs = new List<(string File, string Path, JsonObject Entry, string Model)>();
        foreach (var file in models)
        {
            var variants = Arr(file.Json, "variants");
            for (int vi = 0; vi < variants.Count; vi++)
            {
                var gens = Arr(variants[vi]!.AsObject(), "generations");
                for (int gi = 0; gi < gens.Count; gi++)
                {
                    if (gens[gi]!["stock"] is not JsonObject stock)
                        continue;
                    foreach (var field in TyreFields)
                    {
                        var list = Arr(stock, field);
                        for (int i = 0; i < list.Count; i++)
                            if (Str(list[i]!.AsObject(), "model") is { } model)
                                refs.Add((file.RelativePath, $"/variants/{vi}/generations/{gi}/stock/{field}/{i}", list[i]!.AsObject(), model));
                    }
                }
            }
        }
        if (refs.Count == 0)
            return;
        if (LoadTyreModels(root, findings) is not { } known)
            return;
        foreach (var (file, path, entry, model) in refs)
        {
            if (!known.TryGetValue(model, out var sizes))
            {
                findings.Add(new Finding(file, $"{path}/model", "unknown-tyre-model",
                    $"'{model}' is not in the tyre registry ({TyresIndexPath}); add it there first, then update the copy."));
                continue;
            }
            var text = Str(entry, "size")!;
            if (TyreSize.TryParse(text, out _) is not { } size)
                continue;   // reported as tyre-size
            if (!sizes.TryGetValue(size.Key, out var services))
            {
                findings.Add(new Finding(file, $"{path}/size", "tyre-size-unlisted",
                    $"'{model}' does not list size '{text}' in the tyre registry; add the size there first, then update the copy."));
                continue;
            }
            if (Str(entry, "service") is { } st && services.Count > 0
                && TyreService.TryParse(st, size, out _) is { } service && !services.Contains(service.Key))
                findings.Add(new Finding(file, $"{path}/service", "tyre-size-unlisted",
                    $"'{model}' does not list service description '{st}' for '{text}' in the tyre registry."));
        }
    }

    public const string TyresIndexPath = "vendor/tyres-index.json";

    /// <summary>Index versions of the tyre registry that this tool reads.</summary>
    private static readonly int[] TyresIndexVersions = [3];

    /// <summary>Model id → size key → service descriptions.</summary>
    private static Dictionary<string, Dictionary<string, HashSet<string>>>? LoadTyreModels(string root, List<Finding> findings)
    {
        var path = Path.Combine(root, TyresIndexPath);
        if (!File.Exists(path))
        {
            findings.Add(new Finding(TyresIndexPath, "", "tyres-index", "Stock fitments name tyre models, but the copy of the tyre registry index is missing."));
            return null;
        }
        try
        {
            var json = JsonNode.Parse(File.ReadAllText(path), documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false })!;
            var version = json["version"]?.GetValue<int>();
            if (version is null || !TyresIndexVersions.Contains(version.Value))
                throw new FormatException($"index version {version?.ToString() ?? "(none)"} is not supported; supported: {string.Join(", ", TyresIndexVersions)}.");
            var result = new Dictionary<string, Dictionary<string, HashSet<string>>>(StringComparer.Ordinal);
            foreach (var m in json["models"]!.AsArray())
            {
                var sizes = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                foreach (var e in m!["sizes"]!.AsArray())
                {
                    var services = e!["service"]!.AsArray()
                        .Select(x => x!.GetValue<string>())
                        .ToHashSet(StringComparer.Ordinal);
                    sizes[e["key"]!.GetValue<string>()] = services;
                }
                result[m["id"]!.GetValue<string>()] = sizes;
            }
            return result;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException or ArgumentException
                                       or InvalidOperationException or NullReferenceException)
        {
            findings.Add(new Finding(TyresIndexPath, "", "tyres-index", $"Cannot read the copy of the tyre registry index: {ex.Message}"));
            return null;
        }
    }

    private static void CheckUid(JsonObject owner, string path, Action<string, string, string> add)
    {
        var uid = Guid.Parse(Str(owner, "uid")!);
        if (uid.Version != 7)
            add(path, "uid-not-v7", $"uid must be a UUID version 7 (found version {uid.Version}); generate one with 'orf-vehicles uid'.");
    }

    private static void CheckExternal(JsonArray list, string basePath, IReadOnlyDictionary<string, ExternalSystem>? systems,
        Action<string, string, string> add)
    {
        if (systems is null)
            return;   // The systems list is broken; that is reported once, on schema/systems.json.
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i]!.AsObject();
            var system = Str(e, "system")!;
            var eid = Str(e, "id")!;
            if (!systems.TryGetValue(system, out var s))
                add($"{basePath}/{i}/system", "system-unknown", $"System '{system}' is not listed in schema/systems.json.");
            else if (!s.Pattern.IsMatch(eid) || eid.Any(char.IsControl))
                add($"{basePath}/{i}/id", "external-pattern", $"'{eid}' is not a valid {system} id.");
        }
    }

    private static void CheckProvenance(JsonObject j, Action<string, string, string> add)
    {
        var list = Arr(j, "provenance");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i]!.AsObject();
            var pp = $"/provenance/{i}";
            if (!ids.Add(Str(p, "id")!))
                add($"{pp}/id", "provenance", $"Provenance '{Str(p, "id")}' appears more than once.");
            if (Str(p, "method") is "official" or "published" && Str(p, "source") is null && Str(p, "url") is null)
                add(pp, "provenance", "Official and published sources need a 'source' or a 'url' that others can check.");
            var licence = Str(p, "licence");
            if (licence is not null && !AllowedLicences.Contains(licence, StringComparer.Ordinal))
                add($"{pp}/licence", "provenance", $"Licence '{licence}' is not compatible; use CC0-1.0 or CC-BY-4.0.");
            if (licence == "CC-BY-4.0" && Str(p, "attribution") is null)
                add(pp, "provenance", "CC-BY-4.0 sources need an 'attribution' text.");
        }
    }

    /// <summary>Checks inside one .runsetup file.</summary>
    public static void CheckSetup(SetupFile file, List<Finding> findings)
    {
        var j = file.Json;
        var s = file.Setup;
        void Add(string path, string code, string message) => findings.Add(new Finding(file.RelativePath, path, code, message));

        var folder = file.FolderKind == RunSetupKind.Template ? RegistryLoader.TemplatesFolder : RegistryLoader.ModificationsFolder;
        if (s.Kind != file.FolderKind)
            Add("/kind", "kind-mismatch", $"{folder}/ holds only files of kind '{KindName(file.FolderKind)}'; this one is '{KindName(s.Kind)}'.");

        var orfApplies = SetupVocabulary.Applies(s.Orf);
        if (!orfApplies)
            Add("/orf", "orf-version", $"Registry files must be Open Run Format 1.3 or later; this one is '{s.Orf}'.");

        if (s.Id is { } id)
        {
            if (id.Length > MaxSetupIdLength || !SetupIdPattern().IsMatch(id) || id.Any(char.IsControl))
                Add("/id", "id-syntax", $"'{id}' is not a valid registry id (a-z, 0-9 and single '-', at most {MaxSetupIdLength} characters).");
            if (file.RelativePath != $"{folder}/{id}{RunSetupFile.Extension}")
                Add("/id", "file-name", $"'{id}' must be stored as {folder}/{id}{RunSetupFile.Extension}.");
        }

        // The index ships every file whole: values someone used, vehicle descriptions and application data stay out.
        foreach (var field in new[] { "values", "vehicle", "extensions" })
            if (j.ContainsKey(field))
                Add($"/{field}", "registry-values", $"Registry files must not carry '{field}': the index publishes every file whole.");

        // Entries the readers would ignore on their own: in a curated registry, they are mistakes.
        if (j["parameters"] is JsonObject parameters)
        {
            foreach (var (key, value) in parameters)
            {
                var probe = new JsonObject { ["parameters"] = new JsonObject { [key] = value?.DeepClone() } };
                if (Probe(probe, RunSetupKind.Template).Parameters.Count != 1)
                    Add($"/parameters/{Pointer(key)}", "ignored-entry",
                        "Readers ignore this parameter: its description is malformed, or it has none and the key starts with 'x-' or has a position or '.ref' suffix.");
                else if (orfApplies && !SetupVocabulary.IsStandard(key) && !SetupVocabulary.IsCustom(key))
                    Add($"/parameters/{Pointer(key)}", "nonstandard-key", $"'{key}' is not in the standard vocabulary; non-standard keys start with 'x-'.");
                else if (orfApplies && StandardDescriptionProblem(key, value) is { } problem)
                    Add($"/parameters/{Pointer(key)}", "standard-description", problem);
            }
        }
        else if (j["parameters"] is not null)
            Add("/parameters", "ignored-entry", "Readers ignore 'parameters': it must be an object.");

        if (j["operations"] is JsonArray operations)
        {
            for (int i = 0; i < operations.Count; i++)
            {
                var probe = new JsonObject { ["operations"] = new JsonArray(operations[i]?.DeepClone()) };
                var parsed = Probe(probe, RunSetupKind.Modification).Operations;
                if (parsed.Count != 1)
                    Add($"/operations/{i}", "ignored-entry",
                        "Readers ignore this operation: it is malformed, or it has no description for a key that starts with 'x-' or has a position or '.ref' suffix.");
                else if (orfApplies && parsed[0].Key is { } key && !SetupVocabulary.IsStandard(key) && !SetupVocabulary.IsCustom(key))
                    Add($"/operations/{i}/key", "nonstandard-key", $"'{key}' is not in the standard vocabulary; non-standard keys start with 'x-'.");
                else if (orfApplies && parsed[0].Key is { } stdKey && operations[i]?["description"] is JsonObject d
                         && StandardDescriptionProblem(stdKey, d) is { } problem)
                    Add($"/operations/{i}/description", "standard-description", problem);
            }
        }
        else if (j["operations"] is not null)
            Add("/operations", "ignored-entry", "Readers ignore 'operations': it must be an array.");

        if (j["damperWays"] is not null && s.DamperWays is null)
            Add("/damperWays", "ignored-entry", "Readers ignore 'damperWays': it needs integer 'front' and 'rear' between 0 and 4.");
    }

    // A description of a standard key must keep the vocabulary's type, unit, scope and choices (readers would silently
    // use the vocabulary's instead). Null when it agrees, or when the key is not standard or has no description.
    private static string? StandardDescriptionProblem(string key, JsonNode? description)
    {
        if (!SetupVocabulary.Standard.TryGetValue(key, out var standard) || description is not JsonObject d || d.Count == 0)
            return null;
        var scope = standard.Scope switch { SetupScope.Wheel => "wheel", SetupScope.Axle => "axle", _ => "single" };
        if (Str(d, "type") != standard.Type || Str(d, "scope") != scope || Str(d, "unit") != standard.Unit)
            return $"'{key}' is standard: its description must use type '{standard.Type}', scope '{scope}' and "
                + (standard.Unit is null ? "no unit." : $"unit '{standard.Unit}'.");
        var allowed = standard.Choices?.Select(c => c.Id).ToHashSet(StringComparer.Ordinal) ?? [];
        var ids = (d["choices"] as JsonArray ?? []).Select(c => c?["id"]?.GetValue<string>()).ToList();
        if (ids.Any(id => id is null || !allowed.Contains(id)) || d["allowOther"]?.GetValue<bool>() == true)
            return allowed.Count == 0
                ? $"'{key}' is standard and has no choices; remove 'choices' and 'allowOther'."
                : $"'{key}' is standard: its choices can only be {string.Join(", ", allowed)}, without 'allowOther'.";
        return null;
    }

    private static RunSetup Probe(JsonObject content, RunSetupKind kind)
    {
        content["orf"] = "1.3";
        content["kind"] = KindName(kind);
        content["id"] = "probe";
        content["version"] = 1;
        content["name"] = new JsonObject { ["en"] = "probe" };
        return RunSetupFile.Parse(content.ToJsonString());
    }

    private static string KindName(RunSetupKind kind) => kind switch
    {
        RunSetupKind.Template => "template",
        RunSetupKind.Modification => "modification",
        _ => "setup",
    };

    /// <summary>
    /// Checks across files: unique ids and uids, unique external ids, one make block per make, and references from
    /// generations to templates and from <c>appliesTo</c> to generations.
    /// </summary>
    public static void CheckRegistry(IReadOnlyList<ModelFile> models, IReadOnlyList<SetupFile> setups, List<Finding> findings)
    {
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var uids = new Dictionary<string, string>(StringComparer.Ordinal);
        var externals = new Dictionary<(string, string), string>();
        var makes = new Dictionary<string, (string File, JsonObject Make)>(StringComparer.Ordinal);
        var makeExternals = new Dictionary<(string, string), string>();
        var generations = new HashSet<string>(StringComparer.Ordinal);
        var templateRefs = new List<(string File, string Path, string Template)>();

        foreach (var file in models)
        {
            var j = file.Json;
            void Add(string path, string code, string message) => findings.Add(new Finding(file.RelativePath, path, code, message));

            var id = Str(j, "id")!;
            if (!ids.TryAdd(id, file.RelativePath))
                Add("/id", "duplicate-id", $"'{id}' is already used by {ids[id]}.");
            var uidList = new List<(string Path, string Uid)> { ("/uid", Str(j, "uid")!) };

            var variants = Arr(j, "variants");
            for (int vi = 0; vi < variants.Count; vi++)
            {
                var variant = variants[vi]!.AsObject();
                var gens = Arr(variant, "generations");
                for (int gi = 0; gi < gens.Count; gi++)
                {
                    var gen = gens[gi]!.AsObject();
                    var gp = $"/variants/{vi}/generations/{gi}";
                    var full = GenerationId(id, Str(variant, "id")!, Str(gen, "id")!);
                    generations.Add(full);
                    if (!ids.TryAdd(full, $"{file.RelativePath}:{gp}"))
                        Add($"{gp}/id", "duplicate-id", $"'{full}' is already used by {ids[full]}.");
                    uidList.Add(($"{gp}/uid", Str(gen, "uid")!));
                    if (Str(gen, "template") is { } template)
                        templateRefs.Add((file.RelativePath, $"{gp}/template", template));
                }
            }
            foreach (var (path, uid) in uidList)
                if (!uids.TryAdd(uid, $"{file.RelativePath}:{path}"))
                    Add(path, "duplicate-uid", $"uid {uid} is already used by {uids[uid]}.");

            var external = Arr(j, "external");
            for (int i = 0; i < external.Count; i++)
            {
                var e = external[i]!.AsObject();
                var key = (Str(e, "system")!, Str(e, "id")!);
                if (!externals.TryAdd(key, file.RelativePath))
                    Add($"/external/{i}", "duplicate-external", $"{key.Item1} {key.Item2} is already used by {externals[key]}.");
            }

            var make = j["make"]!.AsObject();
            var makeId = Str(make, "id")!;
            if (makes.TryGetValue(makeId, out var first))
            {
                if (!JsonNode.DeepEquals(first.Make, make))
                    Add("/make", "make-mismatch", $"Make '{makeId}' is described differently in {first.File}; every model of a make repeats the same 'make' block.");
            }
            else
            {
                makes[makeId] = (file.RelativePath, make);
                var makeExternal = Arr(make, "external");
                for (int i = 0; i < makeExternal.Count; i++)
                {
                    var e = makeExternal[i]!.AsObject();
                    var key = (Str(e, "system")!, Str(e, "id")!);
                    if (!makeExternals.TryAdd(key, makeId))
                        Add($"/make/external/{i}", "duplicate-external", $"{key.Item1} {key.Item2} is already used by make '{makeExternals[key]}'.");
                }
            }
        }

        var templates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in setups)
        {
            var id = file.Setup.Id;
            if (id is null)
                continue;
            if (!ids.TryAdd(id, file.RelativePath))
                findings.Add(new Finding(file.RelativePath, "/id", "duplicate-id", $"'{id}' is already used by {ids[id]}."));
            if (IsTemplate(file))
                templates.Add(id);
            for (int i = 0; i < file.Setup.AppliesTo.Count; i++)
            {
                var target = file.Setup.AppliesTo[i];
                if (!generations.Contains(target))
                    findings.Add(new Finding(file.RelativePath, $"/appliesTo/{i}", "unknown-applies-to",
                        $"'{target}' is not a generation of the registry (<make>/<model>/<variant>@<generation>)."));
            }
        }

        foreach (var (file, path, template) in templateRefs)
            if (!templates.Contains(template))
                findings.Add(new Finding(file, path, "unknown-template", $"There is no template '{template}' in templates/."));
    }

    /// <summary>
    /// Composes every template alone, with every generic modification (empty <c>appliesTo</c>) and with every
    /// modification whose <c>appliesTo</c> shares a generation with the template's. Any exception is a
    /// "compose-failed" finding.
    /// </summary>
    public static void CheckComposition(IReadOnlyList<SetupFile> setups, List<Finding> findings,
        Func<RunSetup, IReadOnlyList<RunSetup>, ComposedSetup> compose)
    {
        var templates = setups.Where(IsTemplate).OrderBy(s => s.Setup.Id, StringComparer.Ordinal).ToList();
        var modifications = setups.Where(IsModification).OrderBy(s => s.Setup.Id, StringComparer.Ordinal).ToList();

        foreach (var template in templates)
        {
            try
            {
                compose(template.Setup, []);
            }
            catch (Exception ex)
            {
                findings.Add(new Finding(template.RelativePath, "", "compose-failed", $"The template cannot be composed: {ex.Message}"));
            }
        }

        foreach (var modification in modifications)
        foreach (var template in templates)
        {
            var targets = modification.Setup.AppliesTo;
            if (targets.Count > 0 && !targets.Intersect(template.Setup.AppliesTo, StringComparer.Ordinal).Any())
                continue;
            try
            {
                compose(template.Setup, [modification.Setup]);
            }
            catch (Exception ex)
            {
                findings.Add(new Finding(modification.RelativePath, "", "compose-failed",
                    $"Composing template '{template.Setup.Id}' with this modification fails: {ex.Message}"));
            }
        }
    }

    internal static bool IsTemplate(SetupFile f) => f.FolderKind == RunSetupKind.Template && f.Setup.Kind == RunSetupKind.Template;

    internal static bool IsModification(SetupFile f) => f.FolderKind == RunSetupKind.Modification && f.Setup.Kind == RunSetupKind.Modification;

    internal static string Pointer(string key) => key.Replace("~", "~0").Replace("/", "~1");

    internal static string? Str(JsonObject o, string name) => o[name]?.GetValue<string>();

    internal static JsonArray Arr(JsonObject o, string name) => o[name] as JsonArray ?? [];
}
