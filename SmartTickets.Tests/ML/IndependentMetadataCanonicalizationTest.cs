using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using SmartTickets.ML.Provenance;

namespace SmartTickets.Tests.ML
{
    public class IndependentMetadataCanonicalizationTest
    {
        [Fact]
        public void IndependentCanonicalizationMatchesProduction()
        {
            // Construct deterministic JSON object (without MetadataSHA256)
            var obj = new Dictionary<string, object?>()
            {
                ["Alpha"] = 123,
                ["Beta"] = new[] { 1, 2, 3 },
                ["Gamma"] = "text",
                ["Nested"] = new Dictionary<string, object?> { ["Z"] = true, ["A"] = 1 }
            };

            var options = new JsonSerializerOptions { WriteIndented = false };
            var json = JsonSerializer.Serialize(obj, options);

            // Independent canonicalization implementation (follows documented contract)
            string IndependentCanonical(string jsonText)
            {
                using var doc = JsonDocument.Parse(jsonText);
                return Canonicalize(doc.RootElement);

                static string Canonicalize(JsonElement element)
                {
                    if (element.ValueKind == JsonValueKind.Object)
                    {
                        var entries = new List<string>();
                        foreach (var prop in element.EnumerateObject())
                        {
                            if (prop.NameEquals("MetadataSHA256")) continue;
                            entries.Add(JsonSerializer.Serialize(prop.Name) + ":" + Canonicalize(prop.Value));
                        }
                        entries.Sort(StringComparer.Ordinal);
                        return "{" + string.Join(",", entries) + "}";
                    }

                    if (element.ValueKind == JsonValueKind.Array)
                    {
                        var items = element.EnumerateArray().Select(e => Canonicalize(e)).ToArray();
                        return "[" + string.Join(",", items) + "]";
                    }

                    if (element.ValueKind == JsonValueKind.String)
                        return JsonSerializer.Serialize(element.GetString());

                    if (element.ValueKind == JsonValueKind.Number || element.ValueKind == JsonValueKind.True || element.ValueKind == JsonValueKind.False || element.ValueKind == JsonValueKind.Null)
                        return element.GetRawText();

                    return "null";
                }
            }

            var independentCanonical = IndependentCanonical(json);
            using var sha = SHA256.Create();
            var independentHash = Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(independentCanonical)));

            var productionHash = MetadataGenerator.ComputeCanonicalMetadataHashFromJson(json);

            Assert.Equal(independentHash, productionHash);
        }
    }
}
