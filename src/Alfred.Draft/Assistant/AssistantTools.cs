using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Alfred.Calendar;
using Microsoft.EntityFrameworkCore;

// One thing Alfred can do. Today every tool only reads. A later action (say, creating an appointment) is another
// tool with ReadOnly false, and the assistant refuses to run it until there is a way for the owner to confirm it.
public interface IAssistantTool
{
    string Name { get; }
    string Description { get; }
    JsonNode Parameters { get; }
    bool ReadOnly { get; }
    Task<object> Run(ToolArguments arguments, CancellationToken ct);
}

// What the model sent. Anything wrong is told to the model, which can then ask again.
public sealed class ToolArgumentException(string message) : Exception(message);

public sealed class ToolArguments(JsonObject values)
{
    public string? Text(string name) => values[name] is JsonValue v && v.TryGetValue(out string? s) && s.Trim().Length > 0
        ? s.Trim()[..Math.Min(s.Trim().Length, 200)] : null;
    public bool Flag(string name) => values[name] is JsonValue v && v.TryGetValue(out bool b) && b;
    public decimal? Number(string name) => values[name] is JsonValue v && v.TryGetValue(out decimal d) ? d : null;
    public int Page(string name, int normal, int most) => Math.Clamp((int)(Number(name) ?? normal), 0, most);
    public DateOnly? Date(string name) => Text(name) is not { } text ? null
        : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
        : throw new ToolArgumentException(name + " must be a date written yyyy-MM-dd.");
}

sealed class Tool(string name, string description, JsonNode parameters, Func<ToolArguments, CancellationToken, Task<object>> run)
    : IAssistantTool
{
    public string Name => name;
    public string Description => description;
    public JsonNode Parameters => parameters;
    public bool ReadOnly => true;
    public Task<object> Run(ToolArguments arguments, CancellationToken ct) => run(arguments, ct);
}

// The owner's data as Alfred may see it. The model never writes a query: it picks a tool and its filters, and the
// database does the adding up. Sign-in sessions, tokens, keys and the sign-in tables are never read.
public sealed class AssistantTools(IDbContextFactory<AlfredDb> factory, ReceiptPipeline? receipts, CalendarConnection? calendar)
{
    static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
    static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static string Moment(DateTime utc) => Shell.Local(utc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    static string? Moment(DateTime? utc) => utc is { } value ? Moment(value) : null;

    static JsonObject Field(string type, string description) => new() { ["type"] = type, ["description"] = description };
    static JsonObject Choice(string description, params string[] values) => new()
    { ["type"] = "string", ["description"] = description, ["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray()) };
    static JsonObject Schema(params (string Name, JsonObject Field)[] fields) => new()
    {
        ["type"] = "object", ["additionalProperties"] = false,
        ["properties"] = new JsonObject(fields.Select(f => KeyValuePair.Create(f.Name, (JsonNode?)f.Field))),
    };
    static (string, JsonObject) From => ("from", Field("string", "First date, yyyy-MM-dd, included."));
    static (string, JsonObject) To => ("to", Field("string", "Last date, yyyy-MM-dd, included."));
    static (string, JsonObject) Offset => ("offset", Field("integer", "Rows to skip, for the next page."));

    static (string, JsonObject)[] PostingFilters =>
    [
        From, To,
        ("text", Field("string", "Part of the bank text, for example a shop name, or of the owner's comment.")),
        ("account", Field("string", "Part of the account or group name.")),
        ("category", Field("string", "Part of the category name.")),
        ("direction", Choice("Money in or out.", "in", "out")),
        ("minimum", Field("number", "Smallest amount, without sign.")),
        ("maximum", Field("number", "Largest amount, without sign.")),
        ("receipt", Choice("Only postings with or without a receipt.", "with", "without")),
        ("link", Choice("Only postings with or without a link to another posting.", "with", "without")),
    ];

    public IReadOnlyList<IAssistantTool> All()
    {
        List<IAssistantTool> tools =
        [
            new Tool("get_accounts", "The owner's bank accounts with number, group and balance, and the total balance per currency.",
                Schema(), Accounts),
            new Tool("search_postings", "Bank postings, newest first, with the owner's comment and the posting each one is linked to, "
                + "and the count and the money in and out of everything that matches.",
                Schema([.. PostingFilters, Offset]), SearchPostings),
            new Tool("sum_postings", "Sums of bank postings grouped by month, year, account, category or bank text. Includes transfers between own accounts.",
                Schema([("group_by", Choice("What to add up per.", "month", "year", "account", "category", "text")), .. PostingFilters]), SumPostings),
            new Tool("get_spending", "What the owner spent, as the Analyse tab counts it: transfers, savings and income left out, refunds subtracted, "
                + "matched receipts split into item categories. Use this for questions about spending, shops, supermarkets and categories.",
                Schema(From, To, ("merchant", Field("string", "Part of the shop or payee name.")),
                    ("category", Field("string", "Part of a category or category group name.")),
                    ("supermarkets_only", Field("boolean", "Only supermarket purchases.")),
                    ("group_by", Choice("What to add up per.", "group", "category", "merchant", "month"))), Spending),
            new Tool("search_receipts", "Accepted receipts with store, date, total, comments, item lines and the matched bank posting, newest first.",
                Schema(From, To, ("store", Field("string", "Part of the store name.")),
                    ("item", Field("string", "Part of an item line or comment.")), Offset), SearchReceipts),
            new Tool("get_unidentified_receipts", "Receipt pictures that are not yet accepted as a receipt.", Schema(Offset), Unidentified),
            new Tool("search_trips", "The car's trips with addresses and known places, newest first, with the number, kilometres and minutes of all that match.",
                Schema(From, To, ("place", Field("string", "Part of an address or known place name.")), Offset), Trips),
            new Tool("get_known_places", "The owner's saved places, such as home and work.", Schema(), KnownPlaces),
            new Tool("search_map_places", "Public charge points and McDonald's restaurants on the car map.",
                Schema(("kind", Choice("Which places.", "charge_points", "mcdonalds")),
                    ("text", Field("string", "Part of a name, street, town or postal code."))), MapPlaces),
            new Tool("get_training", "Strength training: exercises, templates with target sets, repetitions and weight in kg, and sessions "
                + "newest first with what was lifted. A weight is per hand, arm or leg when the exercise says so.",
                Schema(From, To, ("exercise", Field("string", "Part of an exercise name. Only that exercise is listed.")), Offset), Training),
            new Tool("get_status_and_settings", "Bank and calendar connections, consent expiry, last synchronization, account groups, "
                + "categories, the owner's category rules and receipt reading.", Schema(), Status),
        ];
        if (calendar != null)
            tools.Add(new Tool("get_calendar_events", "Appointments in the owner's Google calendars within at most 62 days.",
                Schema(From, To), Calendar));
        return tools;
    }

    // ----- Money -----

    async Task<object> Accounts(ToolArguments a, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await (from account in db.Accounts
                          join g in db.AccountGroups on account.AccountGroupId equals g.AccountGroupId
                          orderby g.Position, account.Position
                          select new
                          {
                              name = account.CustomName ?? account.Name, groupName = g.Name, account.Number, account.Currency,
                              account.Balance, account.BalanceUtc, account.HistoryShort
                          }).ToListAsync(ct);
        var totals = await db.Accounts.Where(x => x.Balance != null).GroupBy(x => x.Currency)
            .Select(g => new { currency = g.Key, balance = g.Sum(x => x.Balance!.Value) }).ToListAsync(ct);
        return new
        {
            accounts = rows.Select(r => new
            {
                r.name, group = r.groupName, r.Number, currency = r.Currency.Trim(), r.Balance, balanceAt = Moment(r.BalanceUtc),
                historyIncomplete = r.HistoryShort
            }),
            totals = totals.Select(t => new { currency = t.currency.Trim(), t.balance })
        };
    }

    IQueryable<Row> Filtered(AlfredDb db, ToolArguments a)
    {
        var query = from p in db.Postings
                    join account in db.Accounts on p.AccountId equals account.AccountId
                    join g in db.AccountGroups on account.AccountGroupId equals g.AccountGroupId
                    select new Row
                    {
                        Id = p.PostingId, AccountId = p.AccountId, Date = p.BookingDate, Amount = p.Amount, Text = p.Description,
                        Status = p.Status, Currency = account.Currency, Account = account.CustomName ?? account.Name, Group = g.Name,
                        Category = db.Categories.Where(c => c.CategoryId == p.CategoryId).Select(c => c.Name).FirstOrDefault(),
                        HasReceipt = db.Receipts.Any(r => r.PostingId == p.PostingId), LinkedId = p.LinkedPostingId,
                        // A posting with a receipt has its comment there.
                        Comment = p.Comment ?? db.Receipts.Where(r => r.PostingId == p.PostingId).Select(r => r.Comment).FirstOrDefault()
                    };
        if (a.Date("from") is { } from) query = query.Where(x => x.Date >= from);
        if (a.Date("to") is { } to) query = query.Where(x => x.Date <= to);
        if (a.Text("text") is { } text) query = query.Where(x => x.Text.Contains(text) || x.Comment!.Contains(text));
        if (a.Text("account") is { } name) query = query.Where(x => x.Account.Contains(name) || x.Group.Contains(name));
        if (a.Text("category") is { } category) query = query.Where(x => x.Category!.Contains(category));
        if (a.Text("direction") is "in") query = query.Where(x => x.Amount > 0);
        if (a.Text("direction") is "out") query = query.Where(x => x.Amount < 0);
        if (a.Number("minimum") is { } least) query = query.Where(x => x.Amount >= least || x.Amount <= -least);
        if (a.Number("maximum") is { } most) query = query.Where(x => x.Amount <= most && x.Amount >= -most);
        if (a.Text("receipt") is "with") query = query.Where(x => x.HasReceipt);
        if (a.Text("receipt") is "without") query = query.Where(x => !x.HasReceipt);
        if (a.Text("link") is "with") query = query.Where(x => x.LinkedId != null);
        if (a.Text("link") is "without") query = query.Where(x => x.LinkedId == null);
        return query;
    }

    sealed class Row
    {
        public long Id { get; init; }
        public long AccountId { get; init; }
        public DateOnly Date { get; init; }
        public decimal Amount { get; init; }
        public string Text { get; init; } = "";
        public string Status { get; init; } = "";
        public string Currency { get; init; } = "";
        public string Account { get; init; } = "";
        public string Group { get; init; } = "";
        public string? Category { get; init; }
        public bool HasReceipt { get; init; }
        public long? LinkedId { get; init; }
        public string? Comment { get; init; }
    }

    static async Task<object> Totals(IQueryable<Row> query, CancellationToken ct) =>
        (await query.GroupBy(x => x.Currency).Select(g => new
        {
            currency = g.Key, count = g.Count(), moneyIn = g.Sum(x => x.Amount > 0 ? x.Amount : 0),
            moneyOut = g.Sum(x => x.Amount < 0 ? -x.Amount : 0)
        }).ToListAsync(ct)).Select(t => new { currency = t.currency.Trim(), t.count, t.moneyIn, t.moneyOut });

    async Task<object> SearchPostings(ToolArguments a, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = Filtered(db, a);
        var rows = await query.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id)
            .Skip(a.Page("offset", 0, 100_000)).Take(40).ToListAsync(ct);
        var others = rows.Where(x => x.LinkedId != null).Select(x => x.LinkedId!.Value).ToList();
        var linked = await (from p in db.Postings
                            join account in db.Accounts on p.AccountId equals account.AccountId
                            where others.Contains(p.PostingId)
                            select new { p.PostingId, p.BookingDate, p.Amount, p.Description, account.Currency, Account = account.CustomName ?? account.Name })
            .ToDictionaryAsync(p => p.PostingId, ct);
        object? Other(long? id) => id is { } key && linked.TryGetValue(key, out var p)
            ? new { date = Day(p.BookingDate), p.Amount, currency = p.Currency.Trim(), bankText = p.Description, p.Account } : null;
        return new
        {
            totals = await Totals(query, ct),
            postings = rows.Select(x => new
            {
                date = Day(x.Date), x.Amount, currency = x.Currency.Trim(), bankText = x.Text, x.Account, x.Category,
                status = x.Status, hasReceipt = x.HasReceipt, comment = x.Comment, linkedTo = Other(x.LinkedId)
            })
        };
    }

    async Task<object> SumPostings(ToolArguments a, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = Filtered(db, a);
        async Task<object> Sums<TKey>(System.Linq.Expressions.Expression<Func<Row, TKey>> key, Func<TKey, object?> name)
        {
            var groups = await query.GroupBy(key).Select(g => new
            {
                g.Key, count = g.Count(), moneyIn = g.Sum(x => x.Amount > 0 ? x.Amount : 0),
                moneyOut = g.Sum(x => x.Amount < 0 ? -x.Amount : 0)
            }).OrderByDescending(x => x.moneyOut).Take(120).ToListAsync(ct);
            return new { totals = await Totals(query, ct), groups = groups.Select(g => new { of = name(g.Key), g.count, g.moneyIn, g.moneyOut }) };
        }
        return a.Text("group_by") switch
        {
            "year" => await Sums(x => new { x.Currency, x.Date.Year }, k => new { currency = k.Currency.Trim(), k.Year }),
            "account" => await Sums(x => new { x.Currency, x.Account }, k => new { currency = k.Currency.Trim(), k.Account }),
            "category" => await Sums(x => new { x.Currency, x.Category }, k => new { currency = k.Currency.Trim(), category = k.Category ?? "Ikke kategoriseret" }),
            "text" => await Sums(x => new { x.Currency, x.Text }, k => new { currency = k.Currency.Trim(), bankText = k.Text }),
            _ => await Sums(x => new { x.Currency, x.Date.Year, x.Date.Month }, k => new { currency = k.Currency.Trim(), month = $"{k.Year}-{k.Month:00}" }),
        };
    }

    // The same expenses as the Analyse tab shows, so Alfred and the page agree.
    async Task<object> Spending(ToolArguments a, CancellationToken ct)
    {
        var view = await Analysis.View(factory, receipts, ct, categorise: false);
        var names = view.Groups.SelectMany(g => g.Categories.Select(c => (c.Id, c.Name, Group: g.Name))).ToDictionary(c => c.Id);
        string From_(DateOnly? d, string none) => d is { } value ? Day(value) : none;
        string first = From_(a.Date("from"), "0000"), last = From_(a.Date("to"), "9999");
        bool Has(string value, string? part) => part == null || value.Contains(part, StringComparison.OrdinalIgnoreCase);
        var merchant = a.Text("merchant");
        var category = a.Text("category");
        var parts = (from e in view.Expenses
                     where string.CompareOrdinal(e.Date, first) >= 0 && string.CompareOrdinal(e.Date, last) <= 0
                         && Has(e.Name, merchant) && (!a.Flag("supermarkets_only") || e.Mixed)
                     from p in e.Parts
                     let known = p.Category is { } id && names.ContainsKey(id)
                     let of = known ? names[p.Category!.Value] : (Id: 0L, Name: "Ikke kategoriseret", Group: "Ikke kategoriseret")
                     where category == null || Has(of.Name, category) || Has(of.Group, category)
                     select new { Expense = e, p.Amount, Category = of.Name, of.Group }).ToList();
        var grouped = parts.GroupBy(x => a.Text("group_by") switch
        {
            "merchant" => x.Expense.Name, "month" => x.Expense.Date[..7], "category" => x.Category, _ => x.Group
        }).Select(g => new { of = g.Key, amount = g.Sum(x => x.Amount), purchases = g.Select(x => x.Expense.Id).Distinct().Count() })
            .OrderByDescending(g => g.amount).ToList();
        return new
        {
            currency = "DKK", note = "Spending is positive, refunds negative. Only kroner accounts count.",
            total = parts.Sum(x => x.Amount), purchases = parts.Select(x => x.Expense.Id).Distinct().Count(),
            groups = grouped.Take(80)
        };
    }

    // ----- Receipts -----

    async Task<object> SearchReceipts(ToolArguments a, CancellationToken ct)
    {
        if (receipts == null) return new { receipts = Array.Empty<object>() };
        await using var db = await factory.CreateDbContextAsync(ct);
        var found = (await receipts.Receipts(ct)).AsEnumerable();
        if (a.Date("from") is { } from) found = found.Where(r => r.Date >= from);
        if (a.Date("to") is { } to) found = found.Where(r => r.Date <= to);
        if (a.Text("store") is { } store)
            found = found.Where(r => (r.Merchant ?? "").Contains(store, StringComparison.OrdinalIgnoreCase));
        var list = found.ToList();
        var ids = list.Select(r => r.Id).ToList();
        // As on the receipt pages, the latest reading is the receipt's content.
        var latest = await db.ReceiptExtractions.Where(e => ids.Contains(e.ReceiptId)).GroupBy(e => e.ReceiptId)
            .Select(g => new { Receipt = g.Key, Version = g.Max(e => e.ExtractionId) }).ToDictionaryAsync(v => v.Receipt, v => v.Version, ct);
        if (a.Text("item") is { } item)
        {
            var readings = latest.Values.ToList();
            var inLines = await db.ReceiptLines.Where(l => readings.Contains(l.ExtractionId)
                && (l.OriginalText.Contains(item) || (l.Comment != null && l.Comment.Contains(item))))
                .Select(l => l.ExtractionId).Distinct().ToListAsync(ct);
            var inComment = await db.Receipts.Where(r => ids.Contains(r.ReceiptId) && r.Comment != null && r.Comment.Contains(item))
                .Select(r => r.ReceiptId).ToListAsync(ct);
            list = list.Where(r => inComment.Contains(r.Id) || latest.TryGetValue(r.Id, out var v) && inLines.Contains(v)).ToList();
            ids = list.Select(r => r.Id).ToList();
        }
        var page = list.Skip(a.Page("offset", 0, 100_000)).Take(15).ToList();
        var shown = page.Select(r => r.Id).ToList();
        var saved = await db.Receipts.AsNoTracking().Where(r => shown.Contains(r.ReceiptId))
            .Select(r => new { r.ReceiptId, r.Comment, r.PostingId }).ToListAsync(ct);
        var versions = shown.Where(latest.ContainsKey).Select(id => latest[id]).ToList();
        var lines = (await db.ReceiptLines.AsNoTracking().Where(l => versions.Contains(l.ExtractionId)).OrderBy(l => l.Position)
            .ToListAsync(ct)).ToLookup(l => l.ExtractionId);
        var linked = saved.Where(r => r.PostingId != null).Select(r => r.PostingId!.Value).ToList();
        var postings = await (from p in db.Postings
                              join account in db.Accounts on p.AccountId equals account.AccountId
                              where linked.Contains(p.PostingId)
                              select new { p.PostingId, p.BookingDate, p.Amount, p.Description, Account = account.CustomName ?? account.Name })
            .ToDictionaryAsync(p => p.PostingId, ct);
        return new
        {
            count = list.Count,
            totals = list.Where(r => r.ShownTotal != null).GroupBy(r => r.Currency ?? "DKK")
                .Select(g => new { currency = g.Key, total = g.Sum(r => r.ShownTotal!.Value) }),
            withoutTotal = list.Count(r => r.ShownTotal == null),
            receipts = page.Select(r =>
            {
                var row = saved.Single(s => s.ReceiptId == r.Id);
                var posting = row.PostingId is { } id && postings.TryGetValue(id, out var p) ? p : null;
                return new
                {
                    date = r.Date is { } d ? Day(d) : null, store = r.Merchant, total = r.ShownTotal, currency = r.Currency ?? "DKK",
                    comment = row.Comment, totalMustBeChecked = r.Review,
                    lines = latest.TryGetValue(r.Id, out var version)
                        ? lines[version].Take(60).Select(l => new { text = l.OriginalText, l.Quantity, l.Amount, l.Comment }) : null,
                    bankPosting = posting == null ? null : new { date = Day(posting.BookingDate), posting.Amount, bankText = posting.Description, posting.Account }
                };
            })
        };
    }

    async Task<object> Unidentified(ToolArguments a, CancellationToken ct)
    {
        if (receipts == null) return new { pictures = Array.Empty<object>() };
        var rows = await receipts.Unidentified(ct);
        return new
        {
            count = rows.Count,
            pictures = rows.Skip(a.Page("offset", 0, 100_000)).Take(30).Select(r => new
            {
                file = r.FileName, r.Status, store = r.Merchant, date = r.Date is { } d ? Day(d) : null, total = r.Total, currency = r.Currency
            })
        };
    }

    // ----- The car -----

    async Task<object> Trips(ToolArguments a, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        IQueryable<Trip> query = db.Trips;
        static DateTime Utc(DateOnly date) => TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), Zone);
        if (a.Date("from") is { } from) { var start = Utc(from); query = query.Where(t => t.StartUtc >= start); }
        if (a.Date("to") is { } to) { var end = Utc(to.AddDays(1)); query = query.Where(t => t.StartUtc < end); }
        if (a.Text("place") is { } place)
            query = query.Where(t => db.TripEnds.Any(e => e.TripId == t.TripId && ((e.Address != null && e.Address.Contains(place))
                || (e.RecordedName != null && e.RecordedName.Contains(place))
                || (e.RecordedAddress != null && e.RecordedAddress.Contains(place)))));
        var totals = await query.GroupBy(t => 1).Select(g => new
        {
            count = g.Count(), km = g.Sum(t => t.Km), minutes = g.Sum(t => EF.Functions.DateDiffMinute(t.StartUtc, t.EndUtc))
        }).SingleOrDefaultAsync(ct);
        var trips = await query.OrderByDescending(t => t.StartUtc).Skip(a.Page("offset", 0, 100_000)).Take(40).ToListAsync(ct);
        var ids = trips.Select(t => t.TripId).ToList();
        var ends = await db.TripEnds.AsNoTracking().Where(e => ids.Contains(e.TripId)).ToDictionaryAsync(e => (e.TripId, e.Arrival), ct);
        object? End(long id, bool arrival) => ends.TryGetValue((id, arrival), out var e)
            ? new { address = e.RecordedAddress ?? e.Address, knownPlace = e.RecordedName } : null;
        return new
        {
            count = totals?.count ?? 0, km = totals?.km ?? 0, minutes = totals?.minutes ?? 0,
            trips = trips.Select(t => new { start = Moment(t.StartUtc), end = Moment(t.EndUtc), t.Km, from = End(t.TripId, false), to = End(t.TripId, true) })
        };
    }

    async Task<object> KnownPlaces(ToolArguments a, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return new
        {
            places = await db.KnownPlaces.OrderBy(p => p.Name).Take(200)
                .Select(p => new { p.Name, p.Street, p.Number, p.Zip, p.City, p.Latitude, p.Longitude, diameterMetres = p.Diameter }).ToListAsync(ct)
        };
    }

    async Task<object> MapPlaces(ToolArguments a, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var text = a.Text("text");
        if (a.Text("kind") == "mcdonalds")
        {
            var found = db.Restaurants.Where(r => text == null || r.Name.Contains(text) || r.Address.Contains(text));
            return new
            {
                count = await found.CountAsync(ct),
                restaurants = await found.OrderBy(r => r.Address).Take(20)
                    .Select(r => new { r.Name, r.Address, r.OpeningHours, r.Services, r.Phone, r.Latitude, r.Longitude }).ToListAsync(ct)
            };
        }
        var points = db.ChargePoints.Where(p => text == null || p.Name.Contains(text) || (p.Address != null && p.Address.Contains(text)));
        return new
        {
            count = await points.CountAsync(ct),
            chargePoints = await points.OrderBy(p => p.Name).Take(20)
                .Select(p => new { p.Name, p.Address, p.Provider, p.Plugs, p.MaxPowerKw, p.StandardConnectors, p.FastConnectors, p.RapidConnectors, p.Latitude, p.Longitude }).ToListAsync(ct)
        };
    }

    // ----- Training -----

    async Task<object> Training(ToolArguments a, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var exercises = await db.Exercises.AsNoTracking().OrderBy(e => e.Name).ToDictionaryAsync(e => e.ExerciseId, ct);
        var name = a.Text("exercise");
        var wanted = exercises.Values.Where(e => name == null || e.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.ExerciseId).ToList();
        var query = db.Workouts.AsNoTracking();
        if (a.Date("from") is { } from) query = query.Where(w => w.Date >= from);
        if (a.Date("to") is { } to) query = query.Where(w => w.Date <= to);
        if (name != null) query = query.Where(w => db.WorkoutExercises.Any(e => e.WorkoutId == w.WorkoutId && wanted.Contains(e.ExerciseId)));
        var sessions = await query.OrderByDescending(w => w.Date).ThenByDescending(w => w.WorkoutId)
            .Skip(a.Page("offset", 0, 100_000)).Take(20).ToListAsync(ct);
        var ids = sessions.Select(w => w.WorkoutId).ToList();
        var done = (await db.WorkoutExercises.AsNoTracking().Where(e => ids.Contains(e.WorkoutId) && wanted.Contains(e.ExerciseId))
            .OrderBy(e => e.Position).ToListAsync(ct)).ToLookup(e => e.WorkoutId);
        var templates = await db.WorkoutTemplates.AsNoTracking().OrderBy(t => t.Name).Take(100).ToListAsync(ct);
        var planned = (await db.TemplateExercises.AsNoTracking().OrderBy(e => e.Position).ToListAsync(ct)).ToLookup(e => e.WorkoutTemplateId);
        string Named(long id) => exercises.TryGetValue(id, out var e) ? e.Name : "?";
        return new
        {
            exercises = exercises.Values.Where(e => !e.Deleted && wanted.Contains(e.ExerciseId))
                .Select(e => new { e.Name, weightPer = e.Side.Length > 0 ? e.Side : "total", ownExercise = e.Own }),
            templates = templates.Select(t => new
            {
                t.Name, exercises = planned[t.WorkoutTemplateId].Select(e => new { name = Named(e.ExerciseId), e.Sets, e.Reps, targetKg = e.Weight })
            }),
            count = await query.CountAsync(ct),
            sessions = sessions.Select(w => new
            {
                date = Day(w.Date), w.Name,
                exercises = done[w.WorkoutId].Select(e => new
                { name = Named(e.ExerciseId), targetSets = e.Sets, targetReps = e.Reps, targetKg = e.Weight, usedKg = e.Used, repsPerSet = e.Did, done = e.Done })
            })
        };
    }

    // ----- Connections and settings -----

    async Task<object> Status(ToolArguments a, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        // Named columns only: the row also holds the protected session.
        var connections = await db.SourceConnections.Select(c => new
        { c.Provider, c.Name, c.Status, c.LastSuccessUtc, c.LastAttemptUtc, c.ConsentUntilUtc }).ToListAsync(ct);
        var categories = await db.Categories.Where(c => !c.IsRetired).Select(c => new { c.CategoryId, c.ParentCategoryId, c.Name }).ToListAsync(ct);
        var rules = await db.CategoryRules.Where(r => r.IsActive && r.Source == CategoryRule.Owner).OrderBy(r => r.Pattern).Take(200)
            .Select(r => new { r.Pattern, r.CategoryId }).ToListAsync(ct);
        var quota = receipts == null ? ((int, int)?)null : await receipts.Quota(ct);
        return new
        {
            connections = connections.Select(c => new
            {
                c.Provider, c.Name, c.Status, lastSuccess = Moment(c.LastSuccessUtc), lastAttempt = Moment(c.LastAttemptUtc),
                consentValidUntil = Moment(c.ConsentUntilUtc)
            }),
            accountGroups = await db.AccountGroups.OrderBy(g => g.Position).Select(g => g.Name).ToListAsync(ct),
            categories = categories.Where(c => c.ParentCategoryId == null)
                .Select(g => new { group = g.Name, categories = categories.Where(c => c.ParentCategoryId == g.CategoryId).Select(c => c.Name) }),
            ownCategoryRules = rules.Select(r => new { merchant = r.Pattern, category = categories.FirstOrDefault(c => c.CategoryId == r.CategoryId)?.Name }),
            receiptPagesReadThisMonth = quota?.Item1, receiptPageLimit = quota?.Item2
        };
    }

    async Task<object> Calendar(ToolArguments a, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(Shell.Now);
        var from = a.Date("from") ?? today;
        var to = a.Date("to") ?? from.AddDays(7);
        if (to < from || to.DayNumber - from.DayNumber > 62) throw new ToolArgumentException("Ask for at most 62 days.");
        if (!await calendar!.Connected(ct)) return new { error = "Google Kalender is not connected." };
        try { return await new GoogleCalendar(calendar, await calendar.Access(ct), ct).View(from, to.AddDays(1)); }
        catch (Exception e) when (e is CalendarGoogleException or CalendarInputException or HttpRequestException or JsonException)
        {
            return new { error = "Google Kalender did not answer." };
        }
    }
}
