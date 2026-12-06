# Open Run Format vehicle registry

An open registry of production vehicle models and of setup templates and modifications for
[Open Run Format](https://github.com/openrunformat/spec). Each model generation has a stable, human-readable id and a
permanent `uid`, a few checkable stock facts (wheel fitment and fastening, approved tyres, drive modes) and, when there is one, the template of
setup parameters that suits it. Applications use the registry to propose the parameters of a car's setup sheet and to
link a setup to the model it was made for, whatever application wrote it.

Templates and modifications are ordinary `.runsetup` files (section 11 of the
[specification](https://github.com/openrunformat/spec/blob/main/SPEC.md)): anything here can also be shared, imported
and exported as a file, without depending on this registry.

## Identifiers

| Example | Meaning |
|---|---|
| `example-make` | Make id: 2 to 32 characters (`a-z`, `0-9`, single `-`) |
| `example-make/example-model` | Model id: make id, `/`, model name with the same rules |
| `example-make/example-model/base@gen1` | Generation id: model id, `/`, variant id, `@`, generation id (variant and generation ids follow the same rules) |
| `generic-street`, `mod-coilover-2way` | Template and modification ids: up to 64 characters (`a-z`, `0-9`, single `-`) |

Generation ids are the values a `.runsetup` file uses in `appliesTo`. Model and generation `uid` values (UUID
version 7) never change. Templates and modifications carry a `version` that grows with every change.

## Layout of this repository

| Path | Content |
|---|---|
| `models/<make>/<model>.json` | One file per model with its variants and generations, described by `schema/model.schema.json` |
| `templates/<id>.runsetup` | Templates (`kind: "template"`): generic, or for the generations in `appliesTo` |
| `modifications/<id>.runsetup` | Modifications (`kind: "modification"`): generic packages that add, change or remove parameters |
| `schema/` | JSON schemas of a model file and of the index; `systems.json` lists accepted external id systems |
| `dist/index.json` | Generated index of the whole registry (never edited by hand) |
| `vendor/tyres-index.json` | Pinned copy of the index of the [tyre registry](https://github.com/openrunformat/tyres), used to check the tyre models of stock fitments |
| `tools/` | `orf-vehicles`, the validator and index generator (.NET) |
| `packages/` | The Open Run Format library package the tools build against |
| `.github/` | Continuous integration: validation of every pull request and regeneration of the index |
| `tests/fixtures/` | A synthetic registry used by the tests |

## Index

Applications download one file, `dist/index.json`:
`https://raw.githubusercontent.com/openrunformat/vehicles/main/dist/index.json` (once the repository is public).
Its shape is described by [`schema/index.schema.json`](schema/index.schema.json). It contains every model with its
variants and generations (each with its full generation id in `fullId`), and every template and modification
**whole**, in the `file` field of its entry, so that one download is enough. Contributor details stay in the model files;
the index keeps only the attribution texts of the sources.

## Commands

Requires the .NET SDK named in `global.json`.

```sh
dotnet run --project tools/OrfVehicles -- validate .                       # check every file of the registry
dotnet run --project tools/OrfVehicles -- index . --generated-at <ISO-8601>  # write dist/index.json
dotnet run --project tools/OrfVehicles -- uid                              # print a new uid
dotnet test --solution tools/OrfVehicles.sln                               # run the tool's tests
```

Besides the schema, `validate` checks that ids and uids are unique, that every `appliesTo` names a generation of the
registry, that every generation's `template` exists, that stock tyre sizes are well formed and fit the stock wheels and that
the tyre models they name are in the pinned copy of the tyre registry and list those sizes, that each file sits in the folder of its kind and that every
template can be composed with every generic modification (and with the modifications for its generations).

Each problem is reported as `<file>:<JSON pointer>: <code>: <message>`. The codes are:

| Code | Problem |
|---|---|
| `json` | The file is not valid UTF-8 JSON, or a property appears twice |
| `schema` | A model file does not match `schema/model.schema.json`, or a text or property name holds control characters |
| `runsetup` | A `.runsetup` file is rejected by the Open Run Format reader |
| `systems` | `schema/systems.json` cannot be used |
| `stray-file` | A file that does not belong where it is |
| `file-name` | A file is not stored under the name its id requires |
| `kind-mismatch` | A `.runsetup` file is in the folder of another kind |
| `make-mismatch` | The `make` block does not match the id, or differs between files of the same make |
| `id-syntax` | A template or modification id does not follow the rules |
| `duplicate-id` | An id appears more than once (models, variants, generations, drive modes, templates and modifications) |
| `duplicate-uid` | A uid appears more than once |
| `uid-not-v7` | A uid is not a UUID version 7 |
| `years` | A generation ends before it starts |
| `wheel-diameter` | `wheelDiameterIn` together with a per-axle diameter, only one of `wheelDiameterFrontIn` and `wheelDiameterRearIn`, or both equal |
| `wheel-fastening` | `boltPattern` on centre-lock wheels |
| `tyre-size` | A stock tyre size or service description does not follow the tyre registry's notation, or `zr` or `above300` is set where it does not apply |
| `tyre-fitment` | `tyres` together with a per-axle list, only one of `tyresFront` and `tyresRear`, both equal, a fitment listed twice, or a size whose rim does not match the stock wheel diameter of its axle |
| `unknown-tyre-model` | A stock fitment names a tyre model that is not in `vendor/tyres-index.json` |
| `tyre-size-unlisted` | The named tyre model does not list the fitment's size or its service description |
| `tyres-index` | `vendor/tyres-index.json` is missing or cannot be read while a fitment names a tyre model |
| `provenance` | A source is repeated, cannot be checked, or has an incompatible licence or no attribution |
| `system-unknown` | An external id names a system not listed in `schema/systems.json` |
| `external-pattern` | An external id does not follow the pattern of its system |
| `duplicate-external` | The same external id is linked twice |
| `orf-version` | A `.runsetup` file is older than Open Run Format 1.3 |
| `registry-values` | A template or modification carries `values`, `vehicle` or `extensions` |
| `ignored-entry` | A parameter, operation or `damperWays` that readers would ignore |
| `nonstandard-key` | A key that is neither standard nor starts with `x-` |
| `standard-description` | A description of a standard key with another type, unit or scope than the vocabulary's, or other choices |
| `unknown-template` | A generation names a template that does not exist |
| `unknown-applies-to` | `appliesTo` names a generation that is not in the registry |
| `compose-failed` | A template cannot be composed with a modification |

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md).

## Licences

- **Data** — `models/`, `templates/`, `modifications/`, `schema/`, `dist/`, `vendor/` and `tests/fixtures/` — and this
  documentation are dedicated to the public domain under CC0-1.0 (see [`LICENSE`](LICENSE)). By contributing data you
  dedicate it under CC0-1.0 too.
- **Code** — `tools/` and the continuous integration in `.github/` — is licensed under the Apache License 2.0 (see
  [`tools/LICENSE`](tools/LICENSE) and [`tools/NOTICE`](tools/NOTICE)).
- **`packages/`** holds `OpenRunFormat.<version>.nupkg`, the Open Run Format library the tools build against: an
  Apache-2.0 binary built from [openrunformat/spec](https://github.com/openrunformat/spec), unchanged, under that
  project's licence and notice.

Make and model names are used only to identify the vehicles; they belong to their owners. The registry is not
affiliated with or endorsed by any vehicle manufacturer.
