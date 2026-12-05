using System.Text.Json;
using Search.Infrastructure.OpenSearch;

namespace Search.Tests.Infrastructure;

public class BulkResponseTests
{
    [Fact]
    public void Failures_SemErros_Vazio()
    {
        using var json = JsonDocument.Parse("""{ "errors": false, "items": [ { "index": { "_id": "x", "status": 200 } } ] }""");

        Assert.Empty(BulkResponse.Failures(json));
    }

    [Fact]
    public void Failures_UmItemRecusado_DevolveSoEleComOMotivo()
    {
        var ok = Guid.CreateVersion7();
        var bad = Guid.CreateVersion7();
        using var json = JsonDocument.Parse($$"""
            {
              "errors": true,
              "items": [
                { "index": { "_id": "{{ok}}", "status": 201 } },
                { "index": { "_id": "{{bad}}", "status": 400,
                  "error": { "type": "mapper_parsing_exception", "reason": "failed to parse field [minPrice]" } } }
              ]
            }
            """);

        var failures = BulkResponse.Failures(json);

        var failure = Assert.Single(failures);
        Assert.Equal(bad, failure.Key);
        Assert.Equal("mapper_parsing_exception: failed to parse field [minPrice]", failure.Value);
    }
}
