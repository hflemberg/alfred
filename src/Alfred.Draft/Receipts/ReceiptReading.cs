using System.Globalization;
using System.Text.Json.Nodes;

// Maps the prebuilt receipt result to store, date, total and lines. Unknown values stay empty, never zero.
public sealed record ReadLine(string Text, decimal? Quantity, decimal? UnitPrice, decimal? Amount);
public sealed record ReceiptReading(string? Merchant, DateOnly? PurchaseDate, decimal? Total, string? Currency,
    decimal? Confidence, string Engine, List<ReadLine> Lines, string? Content = null)
{
    // singlePurchase: a PDF is one receipt even when the service reports a document per page.
    public static ReceiptReading Parse(string json, bool singlePurchase = false)
    {
        var result = JsonNode.Parse(json)!;
        var engine = $"{result["modelId"]} {result["apiVersion"]}";
        // A photo with no receipt, or several, cannot be attributed to one purchase.
        var documents = result["documents"] as JsonArray;
        var all = documents?.Select(d => d?["fields"]).Where(f => f != null).ToList() ?? [];
        if (!singlePurchase && documents?.Count != 1) all = [];
        JsonNode? First(string name) => all.Select(f => f![name]).FirstOrDefault(v => v != null);
        // Pages that disagree on the total leave it unknown.
        var total = all.Select(f => f!["Total"]).Where(t => Number(t) != null).Select(Number).Distinct().Count() > 1
            ? null : First("Total");
        var lines = new List<ReadLine>();
        foreach (var item in all.SelectMany(f => f!["Items"]?["valueArray"] as JsonArray ?? []))
        {
            var row = item?["valueObject"];
            var text = Text(item?["content"]) ?? Text(row?["Description"]?["valueString"]) ?? "";
            lines.Add(new(Limit(text, 1000), Number(row?["Quantity"]), Number(row?["Price"]), Number(row?["TotalPrice"])));
        }
        var confidence = new[] { "MerchantName", "TransactionDate", "Total" }
            .Select(name => Value((name == "Total" ? total : First(name))?["confidence"])).Where(value => value != null).Min();
        var currency = Text(total?["valueCurrency"]?["currencyCode"]);
        return new(Text(First("MerchantName")?["valueString"]) is { } merchant ? Limit(merchant, 400) : null,
            DateOnly.TryParseExact(Text(First("TransactionDate")?["valueDate"]), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
            Number(total), currency is { Length: 3 } ? currency : null, confidence, Limit(engine, 400), lines, Text(result["content"]));
    }

    static string? Text(JsonNode? node) =>
        node is JsonValue && node.ToString().Trim() is { Length: > 0 } text ? text : null;
    static decimal? Value(JsonNode? node) => node is JsonValue
        && decimal.TryParse(node.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        && Math.Abs(value) < 1_000_000_000_000m ? value : null;
    static decimal? Number(JsonNode? field) =>
        Value(field?["valueCurrency"]?["amount"]) ?? Value(field?["valueNumber"]);
    static string Limit(string text, int length) => text.Length > length ? text[..length] : text;
}
