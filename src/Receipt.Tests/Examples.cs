// Rendered pages for the component tests.
static class Examples
{
    static readonly ReceiptRow Waiting = new(1, "Syntetisk 01.png", "Pending", null, null, null, null);
    static readonly ReceiptRow Read = new(2, "Syntetisk <02>.png", "Read", "Testkøbmanden", new(2026, 1, 2), 100m, "DKK");

    public static string Page(string state) => state switch
    {
        "hub" => LivePage.Hub(""),
        "long" => ReceiptPages.List([Read with
        {
            FileName = "IMG_20260102_123456789_HDR_redigeret_kopi.jpeg",
            Merchant = "Supermarkedetmedetmegetlangtnavnudenmellemrum", Total = -1234567.89m
        }], null),
        "drive" => ReceiptDrive.Render([("Billede 01.jpg", "sample"), ("Billede 02.heic", null)], "page2"),
        "empty" => ReceiptPages.List([], null),
        "list" => ReceiptPages.List([Read, Waiting], null),
        "disabled" => ReceiptPages.Detail(new(Waiting, []), analysisEnabled: false, null),
        "enabled" => ReceiptPages.Detail(new(Waiting, []), analysisEnabled: true, null),
        "read" => ReceiptPages.Detail(new(Read, [new("Kage", 1, 40m), new("Ulæselig vare", null, null)]), analysisEnabled: true, null),
        _ => throw new ArgumentException(state)
    };
}
