using System.Net;
using Microsoft.EntityFrameworkCore;

// The owner's comments on postings and the links between them, against LocalDB.
static class NoteChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Posting note check failed: " + check); }

    public static async Task Run(HttpClient client, IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline,
        ReceiptOptions options, FakeDrive drive, Func<Task> reset)
    {
        AlfredDb Db() => factory.CreateDbContext();
        async Task<long> Posting(decimal amount, int day, string name = "Syntetisk konto")
        {
            await using var db = Db();
            var account = await db.Accounts.FirstOrDefaultAsync(a => a.Name == name);
            if (account == null)
            {
                db.Add(account = new Account { Name = name });
                await db.SaveChangesAsync();
            }
            var posting = new Posting
            { AccountId = account.AccountId, Amount = amount, BookingDate = new(2026, 1, day), Description = "Syntetisk kortkøb" };
            db.Add(posting);
            await db.SaveChangesAsync();
            return posting.PostingId;
        }
        async Task<Posting> Stored(long id)
        {
            await using var db = Db();
            return await db.Postings.SingleAsync(p => p.PostingId == id);
        }
        async Task<Receipt> Matched(long posting)
        {
            await using var db = Db();
            return await db.Receipts.SingleAsync(r => r.PostingId == posting);
        }
        async Task<HttpStatusCode> Post(string url, params (string Key, object Value)[] form) => (await client.PostAsync(url,
            new FormUrlEncodedContent(form.Select(f => new KeyValuePair<string, string>(f.Key, f.Value.ToString()!))))).StatusCode;
        Task<string> Page(string url) => client.GetStringAsync(url);
        Task<HttpStatusCode> Comment(long posting, string text) => Post($"/konti/postings/{posting}/comment", ("comment", text));

        await reset(); options.Enabled = true;
        drive.Files = [FakeDrive.Image("a", "Bon A.png")];
        var coffee = await Posting(-37.50m, 2);
        var transfer = await Posting(-500m, 3);
        var repaid = await Posting(200m, 4, "Syntetisk opsparing");

        // A posting without a receipt takes a comment. It is trimmed, limited, and an empty one removes it.
        Require(await Comment(transfer, "  Til fælles gave\r\nog kort  ") == HttpStatusCode.OK);
        Require((await Stored(transfer)).Comment == "Til fælles gave\nog kort");
        Require(await Comment(transfer, new string('x', 501)) == HttpStatusCode.BadRequest);
        Require((await Stored(transfer)).Comment == "Til fælles gave\nog kort");
        Require(await Comment(transfer, " ") == HttpStatusCode.OK && (await Stored(transfer)).Comment == null);
        Require(await Comment(999_999, "x") == HttpStatusCode.NotFound);

        // Automatic matching moves the comment to the receipt.
        Require(await Comment(coffee, "Kaffe til mødet") == HttpStatusCode.OK);
        await pipeline.RunAutomatic(default);
        var receipt = await Matched(coffee);
        Require(receipt is { MatchState: "Auto", Comment: "Kaffe til mødet" } && (await Stored(coffee)).Comment == null);
        // A posting with a receipt takes no comment of its own.
        Require(await Comment(coffee, "Senere") == HttpStatusCode.Conflict && (await Stored(coffee)).Comment == null);
        // From the posting the receipt's one comment is changed, bound to the revision seen.
        Task<HttpStatusCode> Shared(string text, int revision) =>
            Post($"/konti/postings/{coffee}/comment", ("comment", text), ("receipt", receipt.ReceiptId), ("revision", revision));
        Require(await Shared("Kaffe til mødet", receipt.GroupingRevision - 1) == HttpStatusCode.Conflict);
        Require(await Shared(new string('x', 600), receipt.GroupingRevision) == HttpStatusCode.OK);
        receipt = await Matched(coffee);
        Require(receipt.Comment!.Length == 600 && receipt.PostingId == coffee && (await Stored(coffee)).Comment == null);
        Require(await Shared(new string('x', 10_001), receipt.GroupingRevision) == HttpStatusCode.BadRequest);
        Require(await Shared(" ", receipt.GroupingRevision) == HttpStatusCode.OK && (await Matched(coffee)).Comment == null);
        receipt = await Matched(coffee);
        Require(await Shared("Kaffe til mødet", receipt.GroupingRevision) == HttpStatusCode.OK);
        receipt = await Matched(coffee);

        // Removing the match leaves the comment on the receipt and the posting empty.
        var id = receipt.ReceiptId;
        Require(await pipeline.Unlink(id, receipt.GroupingRevision, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        await using (var db = Db()) Require((await db.Receipts.SingleAsync(r => r.ReceiptId == id)) is { PostingId: null, Comment: "Kaffe til mødet" });
        Require((await Stored(coffee)).Comment == null);

        // Matching from the posting adds the comment on a new line.
        Require(await Comment(coffee, "Delt med Jonas") == HttpStatusCode.OK);
        var view = (await pipeline.View(id, default))!;
        Require(await Post($"/konti/postings/{coffee}/match", ("receipt", id), ("revision", view.Revision)) == HttpStatusCode.OK);
        view = (await pipeline.View(id, default))!;
        Require(view.Comment == "Kaffe til mødet\nDelt med Jonas" && (await Stored(coffee)).Comment == null);

        // The match and the typed comment saved together on the receipt page keep both, without overwriting either.
        Require(await pipeline.Unlink(id, view.Revision, default) == EditOutcome.Done);
        Require(await Comment(coffee, "Tredje note") == HttpStatusCode.OK);
        view = (await pipeline.View(id, default))!;
        Require(await pipeline.Save(id, view.Revision, new(view.Summary.Merchant, view.Summary.Date, view.Summary.Total,
            view.Summary.Currency, "Skrevet her", null, true, coffee), default) == EditOutcome.Done);
        view = (await pipeline.View(id, default))!;
        Require(view.Linked?.Id == coffee && view.Comment == "Skrevet her\nTredje note" && (await Stored(coffee)).Comment == null);

        // Nothing is shortened, and a long comment can still be saved again.
        Require(await pipeline.Unlink(id, view.Revision, default) == EditOutcome.Done);
        view = (await pipeline.View(id, default))!;
        var longest = new string('a', 2000);
        Task<EditOutcome> Write(ReceiptView shown, string? text) => pipeline.Save(id, shown.Revision,
            new(shown.Summary.Merchant, shown.Summary.Date, shown.Summary.Total, shown.Summary.Currency, text, null), default);
        Require(await Write(view, longest) == EditOutcome.Done);
        Require(await Comment(coffee, new string('b', 500)) == HttpStatusCode.OK);
        view = (await pipeline.View(id, default))!;
        Require(await pipeline.Link(id, view.Revision, coffee, default) == EditOutcome.Done);
        view = (await pipeline.View(id, default))!;
        Require(view.Comment == longest + "\n" + new string('b', 500));
        Require(await Write(view, view.Comment) == EditOutcome.Done);

        // A link goes both ways, one for each posting.
        Task<HttpStatusCode> Link(long from, long to) => Post($"/konti/postings/{from}/link", ("other", to));
        Require(await Link(transfer, transfer) == HttpStatusCode.BadRequest);
        Require(await Link(transfer, 999_999) == HttpStatusCode.NotFound);
        var dialog = await Page($"/konti/postings/{transfer}/link");
        Require(dialog.Contains("Tilknyt postering") && dialog.Contains($"data-other=\"{coffee}\"") && !dialog.Contains($"data-other=\"{transfer}\""));
        Require(!dialog.Contains($"data-other=\"{repaid}\""));
        var opsparing = (await Stored(repaid)).AccountId;
        Require((await Page($"/konti/postings/{transfer}/link?account={opsparing}")).Contains($"data-other=\"{repaid}\""));
        Require((await Page($"/konti/postings/{transfer}/link?account={opsparing}&type=out")).Contains("Ingen udbetalinger at vælge på kontoen."));
        Require((await Page($"/konti/postings/{transfer}/link?account={opsparing}&type=in")).Contains($"data-other=\"{repaid}\""));
        Require(await Link(transfer, repaid) == HttpStatusCode.OK);
        Require((await Stored(transfer)).LinkedPostingId == repaid && (await Stored(repaid)).LinkedPostingId == transfer);
        Require(await Link(coffee, repaid) == HttpStatusCode.Conflict && (await Stored(coffee)).LinkedPostingId == null);
        dialog = await Page($"/konti/postings/{transfer}/link");
        Require(dialog.Contains("Linket postering") && dialog.Contains("Syntetisk opsparing") && dialog.Contains("Fjern link")
            && dialog.Contains($"/konti/postings/{repaid}?tag=link"));
        Require(!(await Page($"/konti/postings/{coffee}/link?account={opsparing}")).Contains($"data-other=\"{repaid}\""));

        // The account page: the link tag on every line, the comment icon only without a receipt.
        var (html, _) = await SavedBankPages.Postings(factory, (await Stored(coffee)).AccountId, new QueryCollection(), default, pipeline);
        Require(html.Contains($"data-link=\"{coffee}\"") && html.Contains($"data-link=\"{transfer}\""));
        Require(html.Contains($"data-note=\"{transfer}\"") && html.Contains($"data-note=\"{coffee}\" data-receipt="));
        // The popup of a posting with a receipt shows the receipt, the way to open it and the way to remove it, nothing else.
        var attached = await Page($"/konti/postings/{coffee}/match");
        Require(attached.Contains("class=\"attached\"") && attached.Contains("Fjern match") && !attached.Contains("choose-filters")
            && attached.Contains("Åbn kvittering"));
        // The category is a button on the line. A choice of the owner's stays when the rules run again.
        Require(html.Contains($"data-category=\"{coffee}\""));
        var categoryOf = async () => (await Stored(coffee)) is var p ? (p.CategoryId, p.ManualCategory) : default;
        var automatic = await categoryOf();
        Require(await Post($"/konti/postings/{coffee}/category", ("category", "402")) == HttpStatusCode.OK && await categoryOf() == (402, true));
        await using (var db = await factory.CreateDbContextAsync()) await Categorizer.Apply(db, default);
        Require(await categoryOf() == (402, true));
        var choosing = await Page($"/konti/postings/{coffee}/category");
        Require(choosing.Contains("Fjern kategori") && choosing.Contains("Tilbage til automatisk (") && choosing.Contains("value=\"402\" selected"));
        Require(await Post($"/konti/postings/{coffee}/category", ("category", "")) == HttpStatusCode.OK && await categoryOf() == (null, true));
        Require(!(await Page($"/konti/postings/{coffee}/category")).Contains("Fjern kategori"));
        Require(await Post($"/konti/postings/{coffee}/category", ("category", "901")) == HttpStatusCode.BadRequest);
        Require(await Post($"/konti/postings/{coffee}/category", ("category", "auto")) == HttpStatusCode.OK && await categoryOf() == automatic);
        // The ticks of the list: the posting with a receipt is left out by some and kept by others, and pages have a size.
        async Task<string> Listed(Dictionary<string,Microsoft.Extensions.Primitives.StringValues> query, int size = 50) =>
            (await SavedBankPages.Postings(factory, (await Stored(coffee)).AccountId, new QueryCollection(query), default, pipeline, size)).Html;
        string line = $"data-tx=\"{coffee}\"";
        Require((await Listed(new() { ["with"] = "1" })).Contains(line) && !(await Listed(new() { ["without"] = "1" })).Contains(line));
        Require((await Listed(new() { ["link"] = "1" })).Contains($"data-link=\"{coffee}\"") == ((await Stored(coffee)).LinkedPostingId != null));
        var categorised = (await Stored(coffee)).CategoryId != null;
        Require((await Listed(new() { ["category"] = "1" })).Contains(line) == categorised && (await Listed(new() { ["nocategory"] = "1" })).Contains(line) != categorised);
        Require(!(await Listed(new() { ["from"] = "01-01-2099" })).Contains(line));
        using (var asked = await client.GetAsync($"/konti/postings/{repaid}?tag=link"))
            Require(asked.RequestMessage!.RequestUri!.Fragment == $"#show-link-{repaid}");

        Require(await Post($"/konti/postings/{repaid}/unlink") == HttpStatusCode.OK);
        Require((await Stored(transfer)).LinkedPostingId == null && (await Stored(repaid)).LinkedPostingId == null);

        // A link and a comment are not the receipt's, so dissolving it leaves the link.
        Require(await Link(coffee, repaid) == HttpStatusCode.OK);
        view = (await pipeline.View(id, default))!;
        Require(await pipeline.Dissolve(id, view.Revision, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        Require((await Stored(coffee)).LinkedPostingId == repaid);
        Console.WriteLine("Posting comment and link checks passed.");
    }
}
