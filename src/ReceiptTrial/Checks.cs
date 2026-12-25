using System.Text.Json;

static class Checks
{
    public static void Run()
    {
        const string example = """
        {"MerchantName":{"valueString":"Synthetic","confidence":0.99},"TransactionDate":{"valueDate":"2020-01-01","confidence":0.96},
        "Total":{"valueCurrency":{"amount":7.5},"confidence":0.99},"Items":{"valueArray":[{"valueObject":{"Description":{"valueString":"Sample"},"TotalPrice":{"valueCurrency":{"amount":7.5}}}}]}}
        """;
        static string Read(string data) => Trial.Assess(JsonDocument.Parse(data).RootElement);
        if (!Read(example).Contains("matches=True") || Read(example).Contains("Synthetic") ||
            !Read(example.Replace("7.5},\"confidence","8.5},\"confidence")).Contains("matches=False") ||
            !Read("{}").Contains("complete=False")) throw new Exception("Checks failed");
        Console.WriteLine("Synthetic checks passed");
    }
}
