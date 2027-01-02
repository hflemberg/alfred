// Rendered pages for the component tests.
static class Examples
{
    static readonly ReceiptRow Waiting = new(1, "Syntetisk 01.png", "Pending", null, null, null, null);
    static readonly ReceiptRow Read = new(2, "Syntetisk <02>.png", "Read", "Testkøbmanden", new(2026, 1, 2), 100m, "DKK",
        Hold: ReceiptGrouping.Sum, With: ["Syntetisk <03>.png"]);
    static readonly ReadingState Off = new(false, 0, 450), On = new(true, 3, 450);
    static readonly ReceiptSummary Summary = new(7, 2, "Syntetisk <02>.png", 2, "Read", "Testkøbmanden", new(2026, 1, 2), 100m, "DKK", false, false);
    static readonly ReceiptView View = new(Summary, 4, [Read with { Accepted = true, ReceiptId = 7, Hold = null },
        new(3, "Bon.pdf", "Read", null, null, null, null, Document: true, Pages: 5, ReceiptId: 7, Accepted: true)],
        [new("Kage", 1, 100m)], null, [new(9, new(2026, 1, 3), -100m, "DKK", "Kort <køb>", "Lønkonto")], Read: true);

    public static string Page(string state) => state switch
    {
        "long" => Tabs([Summary with
        {
            FileName = "IMG_20260102_123456789_HDR_redigeret_kopi.jpeg",
            Merchant = "Supermarkedetmedetmegetlangtnavnudenmellemrum", Total = -1234567.89m
        }], [], true),
        "drive" => ReceiptDrive.Render([("Billede 01.jpg", "sample"), ("Billede 02.heic", null)], "page2"),
        "empty" => Tabs([], [], true),
        "list" => Tabs([Summary, Summary with { Id = 8, Images = 1, ByOwner = true, Matched = true }], [Read, Waiting], true),
        "unidentified" => Tabs([], [Read, Waiting], false),
        "folder" => Shell.Render(Area.Settings, Sections.Folder([new("folder", "Testmappen"), new("trip", "Testmappen › Rejser")], "folder", "", ReceiptPages.FolderFunctions(On))),
        "folder-off" => Shell.Render(Area.Settings, Sections.Folder([], null, "", ReceiptPages.FolderFunctions(Off))),
        "receipt" => ReceiptPages.Receipt(View, [Waiting], null),
        "linked" => ReceiptPages.Receipt(View with { Linked = View.Choices[0] }, [], null),
        "disabled" => ReceiptPages.Detail(new(Waiting, []), analysisEnabled: false, null),
        "enabled" => ReceiptPages.Detail(new(Waiting, []), analysisEnabled: true, null),
        "read" => ReceiptPages.Detail(new(Read, [new("Kage", 1, 40m), new("Ulæselig vare", null, null)]), analysisEnabled: true, null),
        // The account list with the data its editor is filled from. "Faste" is the owner's name for "Budget <Test>".
        "accounts" => Shell.Render(Area.Finance, SavedBankPages.Overview("",
            [("Hverdag", "<a href=\"/konti/11\">Faste</a>"), ("Konti", "<a href=\"/konti/12\">Ferie</a>")],
            """
            {"groups":[{"id":2,"name":"Hverdag","fallback":false,"ids":[11]},{"id":1,"name":"Konti","fallback":true,"ids":[12]},
              {"id":3,"name":"Tom","fallback":false,"ids":[]}],
             "accounts":{"11":{"bank":"Budget <Test>","name":"Faste","balance":"1.000,20 kr."},"12":{"bank":"Ferie","name":"Ferie","balance":"—"}}}
            """, "")),
        _ => throw new ArgumentException(state)
    };

    static string Tabs(List<ReceiptSummary> rows, List<ReceiptRow> loose, bool receipts) =>
        ReceiptPages.Frame(ReceiptPages.Tabs(rows, loose.Select(r => new List<ReceiptRow> { r }).ToList(), receipts, null), !receipts);
}
