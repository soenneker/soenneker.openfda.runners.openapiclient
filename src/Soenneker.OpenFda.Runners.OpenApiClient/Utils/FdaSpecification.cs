using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Utils.Yaml.Abstract;

namespace Soenneker.OpenFda.Runners.OpenApiClient.Utils;

internal static class FdaSpecification
{
    private const string Fields = "https://raw.githubusercontent.com/FDA/open.fda.gov/master/src/constants/fields/";
    private static readonly HttpClient Client = new();

    // Stable public names and paths. Some FDA dictionary filenames predate the API paths.
    private static readonly (string Name, string Path, string Dictionary)[] Datasets =
    [
        ("AnimalAndVeterinaryEvent", "animalandveterinary/event", "animalandveterinaryevent"),
        ("CosmeticEvent", "cosmetic/event", "cosmeticevent"),
        ("Device510K", "device/510k", "deviceclearance"),
        ("DeviceClassification", "device/classification", "deviceclass"),
        ("DeviceCovid19Serology", "device/covid19serology", "devicecovid19serology"),
        ("DeviceEnforcement", "device/enforcement", "deviceenforcement"),
        ("DeviceEvent", "device/event", "deviceevent"),
        ("DevicePma", "device/pma", "devicepma"),
        ("DeviceRecall", "device/recall", "devicerecall"),
        ("DeviceRegistrationListing", "device/registrationlisting", "devicereglist"),
        ("DeviceUdi", "device/udi", "deviceudi"),
        ("DrugDrugsFda", "drug/drugsfda", "drugsfda"),
        ("DrugEnforcement", "drug/enforcement", "drugenforcement"),
        ("DrugEvent", "drug/event", "drugevent"),
        ("DrugLabel", "drug/label", "druglabel"),
        ("DrugNdc", "drug/ndc", "drugndc"),
        ("DrugOrangeBook", "drug/orangebook", "drugorangebook"),
        ("DrugShortages", "drug/shortages", "drugshortages"),
        ("FoodEnforcement", "food/enforcement", "foodenforcement"),
        ("FoodEvent", "food/event", "foodevent"),
        ("OtherHistoricalDocument", "other/historicaldocument", "otherhistoricaldocument"),
        ("OtherNsde", "other/nsde", "othernsde"),
        ("OtherSubstance", "other/substance", "othersubstance"),
        ("OtherUnii", "other/unii", "otherunii"),
        ("ResearchCovidMirnaAndProteomics", "research/covidmirnaandproteomics", "researchcovidmirnaandproteomics"),
        ("ResearchTobaccoDigitalAds", "research/tobaccodigitalads", "researchtobaccodigitalads"),
        ("ResearchTobaccoHarmMenthol", "research/tobaccoharmmenthol", "researchtobaccoharmmenthol"),
        ("ResearchTobaccoPreventionAds", "research/tobaccopreventionads", "researchtobaccopreventionads"),
        ("ResearchTobaccoSmokeFree", "research/tobaccosmokefree", "researchtobaccosmokefree"),
        ("TobaccoProblem", "tobacco/problem", "tobaccoproblem"),
        ("TransparencyCrl", "transparency/crl", "transparencycrl"),
    ];

    internal static async Task Write(string destination, IYamlUtil yaml, CancellationToken token)
    {
        JsonObject document = JsonNode.Parse("""
            {
              "openapi":"3.0.3",
              "info":{"title":"openFDA","version":"1.0","description":"Derived from FDA/open.fda.gov field dictionaries and the openFDA download index."},
              "servers":[{"url":"https://api.fda.gov"}],
              "paths":{},
              "components":{
                "securitySchemes":{"basic":{"type":"http","scheme":"basic","description":"API key as username, empty password."}},
                "schemas":{
                  "Metadata":{"type":"object","properties":{
                    "disclaimer":{"type":"string"},"terms":{"type":"string"},"license":{"type":"string"},"last_updated":{"type":"string"},
                    "results":{"type":"object","properties":{"skip":{"type":"integer"},"limit":{"type":"integer"},"total":{"type":"integer","format":"int64"}}}
                  }}
                }
              },
              "security":[{},{"basic":[]}]
            }
            """)!.AsObject();
        JsonObject schemas = document["components"]!["schemas"]!.AsObject();
        foreach (var (name, path, dictionary) in Datasets)
        {
            string source = await Client.GetStringAsync(Fields + dictionary + ".yaml", token);
            JsonObject fields = JsonNode.Parse(yaml.YamlToJson(source)!)!.AsObject();
            if (fields["properties"] is not JsonObject { Count: > 0 })
                throw new InvalidDataException($"Missing fields for {path}.");

            JsonObject record = Schema(fields, path.Replace("/", ""));
            // Count queries return buckets instead of records.
            record["properties"]!["term"] ??= new JsonObject { ["type"] = "string" };
            record["properties"]!["time"] ??= new JsonObject { ["type"] = "string" };
            record["properties"]!["count"] ??= new JsonObject { ["type"] = "integer", ["format"] = "int64" };
            schemas[name] = record;
            schemas[name + "Response"] = JsonNode.Parse($$$"""
                {
                  "type":"object",
                  "properties":{
                    "meta":{"$ref":"#/components/schemas/Metadata"},
                    "results":{"type":"array","items":{"$ref":"#/components/schemas/{{{name}}}" }}
                  }
                }
                """);
            document["paths"]!["/" + path + ".json"] = JsonNode.Parse($$$"""
                {
                  "get":{
                    "operationId":"get{{{name}}}",
                    "parameters":[
                      {"name":"search","in":"query","schema":{"type":"string"} },
                      {"name":"count","in":"query","schema":{"type":"string"} },
                      {"name":"sort","in":"query","schema":{"type":"string"} },
                      {"name":"skip","in":"query","schema":{"type":"integer"} },
                      {"name":"limit","in":"query","schema":{"type":"integer"} },
                      {"name":"search_after","in":"query","schema":{"type":"string"} }
                    ],
                    "responses":{"200":{"description":"Search results","content":{"application/json":{"schema":{"$ref":"#/components/schemas/{{{name}}}Response"} } } } }
                  }
                }
                """);
        }
        await File.WriteAllTextAsync(destination, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), token);
    }

    internal static JsonObject Schema(JsonObject field, string path)
    {
        string type = WireTypes.Resolve(path) ?? (field["properties"] != null ? "object" : field["type"]?.ToString() switch
        {
            "array" => "array",
            "object" => "object",
            "boolean" => "boolean",
            "integer" or "integers" => "integer",
            "number" or "float" or "double" => "number",
            _ => "string"
        });

        var schema = new JsonObject { ["type"] = type };
        if (type == "array")
            schema["items"] = Schema(field["items"] as JsonObject ?? (field["properties"] != null ? field : new JsonObject()), path + "[]");
        else if (type == "object")
        {
            var properties = new JsonObject();
            if ((field["properties"] ?? field["items"]?["properties"]) is JsonObject children)
            {
                foreach (var (key, value) in children)
                {
                    string child = path + "." + key;
                    // Preserve heterogeneous fields through Kiota's AdditionalData.
                    if (value is JsonObject entry && WireTypes.Resolve(child) != "mixed")
                        properties[key] = Schema(entry, child);
                }
            }
            schema["properties"] = properties;
        }
        return schema;
    }
}
