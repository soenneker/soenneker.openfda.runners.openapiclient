using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Soenneker.OpenFda.Runners.OpenApiClient.Utils;

namespace Soenneker.OpenFda.Runners.OpenApiClient.Tests;

public sealed class OpenFdaOpenApiClientRunnerTests
{
    [Test]
    public async Task PreservesNestedProductFieldsWhenCorrectingArrayShape()
    {
        JsonObject field = JsonNode.Parse("""
            {"type":"object","properties":{"brand_name":{"type":"string"}}}
            """)!.AsObject();
        JsonObject schema = FdaSpecification.Schema(field, "drugdrugsfda.products");
        await Assert.That(schema["type"]!.ToString()).IsEqualTo("array");
        await Assert.That(schema["items"]!["properties"]!["brand_name"]!["type"]!.ToString()).IsEqualTo("string");
    }
}
