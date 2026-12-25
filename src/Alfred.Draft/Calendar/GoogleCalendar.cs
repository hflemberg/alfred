using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;

namespace Alfred.Calendar;

public sealed record CalendarListItem(string Id, string Name, string Group, string Color, string Zone, string Access, bool Primary)
{
    public bool Writable => Access is "owner" or "writer" or "writerWithoutPrivateAccess";
}

public sealed record CalendarChange(string Calendar, string? Id, string? Etag, string Scope, bool? Send, CalendarForm? Event,
    string? SeriesEtag = null, Guid? RequestId = null);
public sealed class CalendarInviteException : Exception;

public sealed class GoogleCalendar(CalendarConnection connection, string token, CancellationToken ct)
{
    static readonly CultureInfo Iso = CultureInfo.InvariantCulture;
    static readonly HttpMethod Patch = HttpMethod.Patch;

    static string Path(string calendar) => "calendars/" + Uri.EscapeDataString(calendar) + "/events";
    static string Path(string calendar, string id) => Path(calendar) + "/" + Uri.EscapeDataString(id);
    static string Query(string path, params (string Name, string Value)[] values) =>
        QueryHelpers.AddQueryString(path, values.Select(value => KeyValuePair.Create<string, string?>(value.Name, value.Value)));
    static string Stamp(DateTimeOffset time) => time.ToString("yyyy-MM-dd'T'HH:mm:sszzz", Iso);
    static DateTimeOffset Boundary(DateOnly day) => EventFields.At(day, TimeOnly.MinValue, EventFields.Zone(EventFields.Copenhagen));

    async Task<List<JsonObject>> Pages(string path, int maximum = 100)
    {
        var items = new List<JsonObject>();
        var page = "";
        do
        {
            if (maximum-- == 0) throw new CalendarInputException("Google returnerede for mange resultater til denne handling.");
            var response = await connection.Request(HttpMethod.Get, page.Length == 0 ? path : Query(path, ("pageToken", page)), token, ct);
            items.AddRange(EventFields.Objects(response["items"]));
            page = response.Text("nextPageToken");
        } while (page.Length != 0);
        return items;
    }

    public async Task<CalendarListItem[]> Calendars()
    {
        var rows = await Pages("users/me/calendarList?showHidden=true&maxResults=250");
        return rows.Where(row => row.Text("id").Length != 0 && !row.Flag("deleted")).Select(row =>
        {
            var id = row.Text("id");
            var access = row.Text("accessRole");
            var group = access == "owner" ? "Egne" : id.Contains("#holiday@", StringComparison.OrdinalIgnoreCase)
                ? "Helligdage" : id.EndsWith("@import.calendar.google.com", StringComparison.OrdinalIgnoreCase)
                    || id.EndsWith("@group.v.calendar.google.com", StringComparison.OrdinalIgnoreCase) ? "Abonnementer" : "Delte";
            var label = row.Text("summaryOverride");
            if (label.Length == 0) label = row.Text("summary");
            return new CalendarListItem(id, label.Length == 0 ? "Kalender" : label, group, CalendarColour(row.Text("backgroundColor")),
                row.Text("timeZone") is { Length: > 0 } zone ? zone : EventFields.Copenhagen, access, row.Flag("primary"));
        }).OrderByDescending(calendar => calendar.Primary).ToArray();
    }

    static string CalendarColour(string hex)
    {
        var palette = new (string Name, int R, int G, int B)[]
        {
            ("blue", 66, 133, 244), ("green", 51, 182, 121), ("purple", 142, 36, 170),
            ("orange", 246, 147, 45), ("teal", 22, 167, 162), ("rose", 213, 72, 108)
        };
        if (hex.Length != 7 || hex[0] != '#' || !int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, Iso, out var rgb)) return "blue";
        static int Square(int x) => x * x;
        return palette.MinBy(c => Square(c.R - (rgb >> 16)) + Square(c.G - (rgb >> 8 & 255)) + Square(c.B - (rgb & 255))).Name;
    }

    public async Task<object> View(DateOnly start, DateOnly end)
    {
        if (end <= start || end.DayNumber - start.DayNumber > 370) throw new CalendarInputException("Perioden er ugyldig.");
        var calendars = await Calendars();
        using var limit = new SemaphoreSlim(4);
        var results = await Task.WhenAll(calendars.Select(async calendar =>
        {
            await limit.WaitAsync(ct);
            try
            {
                var path = Query(Path(calendar.Id), ("singleEvents", "true"), ("maxResults", "2500"),
                    ("timeMin", Stamp(Boundary(start))), ("timeMax", Stamp(Boundary(end))), ("timeZone", EventFields.Copenhagen),
                    ("fields", "nextPageToken,items(id,summary,start,end,status,colorId,eventType,locked)"));
                var events = await Pages(path);
                return (Failed: false, Items: events.Where(item => item.Text("status") != "cancelled").Select(item =>
                {
                    var dates = EventFields.Dates(item, EventFields.Copenhagen);
                    return (object)new
                    {
                        id = item.Text("id"), calendar = calendar.Id, title = Title(item, calendar),
                        allDay = item["start"].Text("date").Length != 0, dates.Start, dates.End, dates.StartTime, dates.EndTime,
                        color = EventFields.Colours.FirstOrDefault(c => c.Value == item.Text("colorId")).Key ?? ""
                    };
                }).ToArray());
            }
            catch (CalendarGoogleException e) when (e.Status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound && !e.Reconnect)
            {
                return (Failed: true, Items: Array.Empty<object>());
            }
            finally { limit.Release(); }
        }));
        return new { calendars, events = results.SelectMany(result => result.Items), partial = results.Any(result => result.Failed) };
    }

    static string Title(JsonObject item, CalendarListItem calendar) =>
        item.Text("summary") is { Length: > 0 } title ? title : calendar.Access is "freeBusyReader" or "reader"
            or "writerWithoutPrivateAccess" ? "Optaget" : "(Uden titel)";

    async Task<CalendarListItem> Calendar(string id, bool writable = false)
    {
        var result = (await Calendars()).FirstOrDefault(c => c.Id == id && (!writable || c.Writable));
        return result ?? throw new CalendarInputException(writable ? "Kalenderen er skrivebeskyttet." : "Kalenderen er ikke tilgængelig.");
    }

    Task<JsonObject> Get(string calendar, string id) => connection.Request(HttpMethod.Get, Path(calendar, id), token, ct);
    static bool Editable(JsonObject item, CalendarListItem calendar) => calendar.Writable && !item.Flag("locked")
        && item.Text("eventType") is "" or "default" && item.Text("status") != "cancelled"
        && !(calendar.Access == "writerWithoutPrivateAccess" && item.Text("summary").Length == 0
            && item.Text("visibility") is "private" or "confidential" && !item["organizer"].Flag("self"));

    public async Task<object> Details(string calendarId, string id)
    {
        var calendar = await Calendar(calendarId);
        var item = await Get(calendarId, id);
        var masterId = item.Text("recurringEventId");
        var master = masterId.Length == 0 ? item : await Get(calendarId, masterId);
        var form = EventFields.Read(item, calendarId, calendar.Zone);
        var (repeat, until, _) = EventFields.Pattern(master);
        return new
        {
            id, etag = item.Text("etag"), seriesEtag = master.Text("etag"),
            editable = Editable(item, calendar), recurring = masterId.Length != 0,
            guests = EventFields.HasGuests(item), seriesGuests = EventFields.HasGuests(master),
            form = form with { Repeat = repeat, Until = until },
            title = Title(item, calendar)
        };
    }

    static JsonObject Blend(JsonObject basis, JsonObject patch)
    {
        foreach (var (key, value) in patch) basis[key] = value?.DeepClone();
        return basis;
    }

    static void Notification(bool? send, bool guests)
    {
        if (send is null && guests) throw new CalendarInviteException();
    }

    static string WithUpdates(string path, bool? send) => Query(path, ("sendUpdates", send == true ? "all" : "none"));
    static string WithData(string path) => Query(path, ("supportsAttachments", "true"), ("conferenceDataVersion", "1"));

    public async Task Change(CalendarChange change, bool delete)
    {
        var source = await Calendar(change.Calendar, writable: true);
        var form = change.Event;
        if (!delete && form is null) throw new CalendarInputException("Aftalen mangler.");
        if (change.Scope is not ("one" or "following" or "all") || delete && change.Id is null)
            throw new CalendarInputException("Aftalens omfang er ugyldigt.");
        var destination = form is null || form.Calendar == source.Id ? source : await Calendar(form.Calendar, writable: true);
        if (change.Id is null)
        {
            var created = EventFields.Patch(form!);
            Notification(change.Send, EventFields.HasGuests(created));
            created["id"] = (change.RequestId ?? Guid.NewGuid()).ToString("N");
            try
            {
                await connection.Request(HttpMethod.Post, WithData(WithUpdates(Path(destination.Id), change.Send)), token, ct, created);
            }
            catch (CalendarGoogleException e) when (e.Status == HttpStatusCode.Conflict)
            {
                throw new CalendarInputException("Aftalen er allerede oprettet. Luk editoren, og åbn aftalen i kalenderen.");
            }
            return;
        }

        var item = await Get(source.Id, change.Id);
        if (!Editable(item, source)) throw new CalendarInputException("Aftalen er skrivebeskyttet.");
        if (string.IsNullOrEmpty(change.Etag) || change.Etag != item.Text("etag"))
            throw new CalendarGoogleException(HttpStatusCode.PreconditionFailed);
        var masterId = item.Text("recurringEventId");
        if (change.Scope == "one" || masterId.Length == 0)
        {
            await EditOne(change, source, destination, item, form, delete, masterId.Length != 0);
            return;
        }

        var master = await Get(source.Id, masterId);
        if (!Editable(master, source)) throw new CalendarInputException("Serien er skrivebeskyttet.");
        if (string.IsNullOrEmpty(change.SeriesEtag) || change.SeriesEtag != master.Text("etag"))
            throw new CalendarGoogleException(HttpStatusCode.PreconditionFailed);
        var exceptions = await Exceptions(source.Id, masterId);
        var original = item["originalStartTime"];
        var boundary = Order(original);
        var affected = exceptions.Where(other => change.Scope == "all" || Order(other["originalStartTime"]) >= boundary).ToList();
        Notification(change.Send, EventFields.HasGuests(master) || EventFields.HasGuests(item) || affected.Any(EventFields.HasGuests)
            || form is { Guests.Length: > 0 } or { Optional.Length: > 0 });
        if (change.Scope == "all")
        {
            await EditAll(change, source, destination, item, master, form, delete, affected.Count > 0);
            return;
        }
        await EditFollowing(change, source, destination, item, master, original, form, delete, affected);
    }

    async Task EditOne(CalendarChange change, CalendarListItem source, CalendarListItem destination, JsonObject item,
        CalendarForm? form, bool delete, bool instance)
    {
        if (instance && source.Id != destination.Id)
            throw new CalendarInputException("En enkelt aftale i en serie kan ikke flyttes til en anden kalender.");
        var path = Path(source.Id, change.Id!);
        if (delete)
        {
            Notification(change.Send, EventFields.HasGuests(item));
            await connection.Request(HttpMethod.Delete, WithUpdates(path, change.Send), token, ct, etag: item.Text("etag"));
            return;
        }
        var original = EventFields.Read(item, source.Id, source.Zone);
        var patch = EventFields.Patch(form!, item, original, includeRecurrence: !instance);
        Notification(change.Send, EventFields.HasGuests(item) || EventFields.HasGuests(patch));
        await SaveAndMove(source, destination, item, patch, change.Send);
    }

    async Task SaveAndMove(CalendarListItem source, CalendarListItem destination, JsonObject item, JsonObject patch, bool? send)
    {
        var path = Path(source.Id, item.Text("id"));
        var moving = source.Id != destination.Id;
        if (moving && item["organizer"] is not null && !item["organizer"].Flag("self"))
            throw new CalendarInputException("Kun arrangørens kalender kan flytte aftalen.");
        var updated = patch.Count == 0 ? item : await connection.Request(Patch, WithData(WithUpdates(path, moving ? false : send)),
            token, ct, patch, item.Text("etag"));
        if (moving)
        {
            try
            {
                await connection.Request(HttpMethod.Post, Query(WithUpdates(path + "/move", send), ("destination", destination.Id)),
                    token, ct, etag: updated.Text("etag"));
            }
            catch (Exception e) when (patch.Count != 0 && e is (CalendarGoogleException or HttpRequestException or OperationCanceledException))
            {
                throw new CalendarInputException("Ændringerne blev gemt, men flytningen mislykkedes. Åbn aftalen igen.");
            }
        }
    }

    async Task<List<JsonObject>> Exceptions(string calendar, string master)
    {
        // With singleEvents off, Google lists masters and exceptions, not generated instances.
        // Include cancelled exceptions, whose original start may differ from their displayed start.
        var rows = await Pages(Query(Path(calendar), ("showDeleted", "true"), ("maxResults", "2500"),
            ("fields", "nextPageToken,items(id,attendees,originalStartTime,recurringEventId,status)")));
        return rows.Where(row => row.Text("recurringEventId") == master).ToList();
    }

    static long Order(JsonNode? start) => start.Text("date") is { Length: > 0 } day
        ? EventFields.Date(day).ToDateTime(TimeOnly.MinValue).Ticks : EventFields.Instant(start).UtcTicks;

    async Task EditAll(CalendarChange change, CalendarListItem source, CalendarListItem destination, JsonObject item,
        JsonObject master, CalendarForm? form, bool delete, bool hasExceptions)
    {
        if (delete)
        {
            await connection.Request(HttpMethod.Delete, WithUpdates(Path(source.Id, master.Text("id")), change.Send),
                token, ct, etag: master.Text("etag"));
            return;
        }
        var root = EventFields.Read(master, source.Id, source.Zone);
        var instance = EventFields.Read(item, source.Id, source.Zone) with { Repeat = root.Repeat, Until = root.Until };
        var patch = EventFields.Patch(form!, item, instance);
        if (hasExceptions && (patch.ContainsKey("start") || patch.ContainsKey("recurrence")))
            throw new CalendarInputException("Serien har ændrede eller aflyste aftaler. Skift tidspunkt eller gentagelse i Google Kalender.");
        if (patch.ContainsKey("attendees"))
        {
            // Merge against the master so even a changed guest list retains the master's responses.
            patch["attendees"] = EventFields.Patch(form!, master, root)["attendees"]?.DeepClone();
        }
        if (patch.ContainsKey("start"))
        {
            var originalStart = item["originalStartTime"];
            var originalDay = originalStart.Text("date") is { Length: > 0 } day ? EventFields.Date(day)
                : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(EventFields.Instant(originalStart), EventFields.Zone(root.Zone)).DateTime);
            var start = EventFields.Date(form!.Start);
            var shifted = EventFields.Date(root.Start).AddDays(start.DayNumber - originalDay.DayNumber);
            var duration = EventFields.Date(form.End).DayNumber - start.DayNumber;
            var shiftedForm = form with { Start = shifted.ToString("yyyy-MM-dd", Iso), End = shifted.AddDays(duration).ToString("yyyy-MM-dd", Iso) };
            (patch["start"], patch["end"]) = EventFields.Timing(shiftedForm, master, root);
            if (form.Until.Length != 0 && EventFields.Date(form.Until) < shifted)
                throw new CalendarInputException("Gentagelsen kan ikke slutte før seriens startdato.");
        }
        await SaveAndMove(source, destination, master, patch, change.Send);
    }

    async Task EditFollowing(CalendarChange change, CalendarListItem source, CalendarListItem destination, JsonObject item,
        JsonObject master, JsonNode? original, CalendarForm? form, bool delete, IReadOnlyList<JsonObject> affected)
    {
        var root = EventFields.Read(master, source.Id, source.Zone);
        if (root.Repeat is "none" or "custom")
            throw new CalendarInputException("Denne serie kan kun deles i Google Kalender.");
        var first = Order(original) == Order(master["start"]);
        if (first)
        {
            await EditAll(change, source, destination, item, master, form, delete, affected.Count > 0);
            return;
        }
        if (!delete && affected.Count != 0)
            throw new CalendarInputException("Serien har ændrede eller aflyste aftaler fra den valgte dato. Del serien i Google Kalender.");
        var (_, _, count) = EventFields.Pattern(master);
        int? remaining = null;
        var before = original.Text("date") is { Length: > 0 } day
            ? EventFields.Date(day).AddDays(-1).ToString("yyyyMMdd", Iso)
            : EventFields.UtcRuleTime(EventFields.Instant(original).AddSeconds(-1));
        var truncation = EventFields.Rule(root);
        var rule = truncation[0]!.GetValue<string>().Split(";UNTIL=", 2)[0];
        if (count is not null && !delete && form!.Repeat == root.Repeat && form.Until == root.Until)
        {
            // Count original starts, including earlier exceptions moved past the split date.
            var prior = await Pages(Query(Path(source.Id, master.Text("id")) + "/instances",
                ("showDeleted", "true"), ("maxResults", "2500"),
                ("fields", "nextPageToken,items(id,originalStartTime)")));
            remaining = count - prior.Count(e => Order(e["originalStartTime"]) < Order(original));
            if (remaining <= 0) throw new CalendarInputException("Seriens resterende antal aftaler kunne ikke fastslås.");
        }
        var shortened = new JsonObject { ["recurrence"] = new JsonArray(rule + ";UNTIL=" + before) };
        var path = Path(source.Id, master.Text("id"));
        if (delete)
        {
            await connection.Request(Patch, WithData(WithUpdates(path, change.Send)), token, ct, shortened, master.Text("etag"));
            return;
        }
        var previous = EventFields.Read(item, source.Id, source.Zone) with { Repeat = root.Repeat, Until = root.Until };
        var newSeries = EventFields.CopyForSplit(master);
        var changes = EventFields.Patch(form!, item, previous);
        // Use the chosen instance's timing, keeping the original instant of an unchanged ambiguous time.
        (changes["start"], changes["end"]) = EventFields.Timing(form!, item, previous);
        changes["recurrence"] = EventFields.Rule(form!, remaining);
        Blend(newSeries, changes);
        // Inserting first leaves the original intact if Google refuses a field on the new series.
        // Use a client-generated ID so recovery can address precisely the new copy.
        var newId = (change.RequestId ?? Guid.NewGuid()).ToString("N");
        newSeries["id"] = newId;
        try
        {
            await connection.Request(HttpMethod.Post, WithData(WithUpdates(Path(destination.Id), change.Send)), token, ct, newSeries);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException
            or CalendarGoogleException { Status: HttpStatusCode.Conflict or >= HttpStatusCode.InternalServerError })
        {
            throw new CalendarInputException("Google bekræftede ikke den nye serie. Kontrollér kalenderen før du prøver igen.");
        }
        try
        {
            await connection.Request(Patch, WithData(WithUpdates(path, change.Send)), token, ct, shortened, master.Text("etag"));
        }
        catch (CalendarGoogleException e) when ((int)e.Status is >= 400 and < 500)
        {
            using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await connection.Request(HttpMethod.Delete, WithUpdates(Path(destination.Id, newId), change.Send), token, recovery.Token);
            }
            catch (Exception failure) when (failure is CalendarGoogleException or HttpRequestException or OperationCanceledException)
            {
                throw new CalendarInputException("Serien kunne ikke deles færdig. Kontrollér begge serier i Google Kalender.");
            }
            throw;
        }
        catch (Exception e) when (e is CalendarGoogleException or HttpRequestException or OperationCanceledException)
        {
            throw new CalendarInputException("Google bekræftede ikke delingen. Kontrollér begge serier før du prøver igen.");
        }
    }
}
