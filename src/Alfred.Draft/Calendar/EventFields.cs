using System.Globalization;
using System.Net.Mail;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Alfred.Calendar;

public sealed class CalendarInputException(string message) : Exception(message);

public sealed record CalendarForm
{
    public string Title { get; init; } = "";
    public string Calendar { get; init; } = "";
    public bool AllDay { get; init; }
    public string Start { get; init; } = "";
    public string End { get; init; } = "";
    public string StartTime { get; init; } = "09:00";
    public string EndTime { get; init; } = "10:00";
    public string Zone { get; init; } = EventFields.Copenhagen;
    public string Repeat { get; init; } = "none";
    public string Until { get; init; } = "";
    public string Color { get; init; } = "";
    public string Location { get; init; } = "";
    public string Description { get; init; } = "";
    public string Guests { get; init; } = "";
    public string Optional { get; init; } = "";
    public string Notify { get; init; } = "default";
    public int Minutes { get; init; } = 10;
    public string Availability { get; init; } = "busy";
    public string Visibility { get; init; } = "default";
    public string EventStatus { get; init; } = "confirmed";
    public bool GuestInvite { get; init; } = true;
    public bool GuestList { get; init; } = true;
    public bool GuestEdit { get; init; }
}

public static class EventFields
{
    public const string Copenhagen = "Europe/Copenhagen";
    static readonly CultureInfo Iso = CultureInfo.InvariantCulture;
    public static readonly IReadOnlyDictionary<string, string> Colours = new Dictionary<string, string>
    {
        ["blue"] = "9", ["green"] = "10", ["purple"] = "3", ["orange"] = "6", ["teal"] = "7", ["rose"] = "4"
    };
    static readonly IReadOnlyDictionary<string, string> Rules = new Dictionary<string, string>
    {
        ["daily"] = "DAILY", ["weekdays"] = "WEEKLY;BYDAY=MO,TU,WE,TH,FR",
        ["weekly"] = "WEEKLY", ["monthly"] = "MONTHLY", ["yearly"] = "YEARLY"
    };
    static readonly string[] PropertyCopies =
    [
        "summary", "description", "location", "start", "end", "recurrence", "attendees",
        "reminders", "transparency", "visibility", "status", "colorId", "guestsCanInviteOthers",
        "guestsCanSeeOtherGuests", "guestsCanModify", "attachments", "conferenceData", "extendedProperties",
        "source", "anyoneCanAddGuests", "endTimeUnspecified"
    ];

    public static string Text(this JsonNode? node, string key) =>
        node?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    public static bool Flag(this JsonNode? node, string key, bool fallback = false) =>
        node?[key] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;

    public static IEnumerable<JsonObject> Objects(JsonNode? node) =>
        node is JsonArray array ? array.OfType<JsonObject>() : [];

    public static DateOnly Date(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", Iso, DateTimeStyles.None, out var date) && date.Year is >= 1900 and <= 9998
            ? date : throw new CalendarInputException("Angiv en gyldig dato.");

    public static TimeZoneInfo Zone(string id)
    {
        // Google accepts IANA zone names.
        if (!TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _) || !TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            throw new CalendarInputException("Angiv en gyldig IANA-tidszone, f.eks. Europe/Copenhagen.");
        return zone;
    }

    public static DateTimeOffset At(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time);
        if (zone.IsInvalidTime(local))
            throw new CalendarInputException("Det valgte klokkeslæt findes ikke ved skift til sommertid.");
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    public static DateTimeOffset Instant(JsonNode? time) =>
        DateTimeOffset.TryParse(time.Text("dateTime"), Iso, DateTimeStyles.RoundtripKind, out var value)
            ? value : throw new CalendarInputException("Aftalens tid kunne ikke læses.");

    public static (JsonObject Start, JsonObject End) Timing(CalendarForm form, JsonObject? original = null, CalendarForm? current = null)
    {
        var start = Date(form.Start);
        var end = Date(form.End);
        if (form.AllDay && end >= start)
            return (new() { ["date"] = start.ToString("yyyy-MM-dd", Iso) },
                new() { ["date"] = end.AddDays(1).ToString("yyyy-MM-dd", Iso) });
        if (form.AllDay) throw new CalendarInputException("Slut skal ligge efter start.");
        if (!TimeOnly.TryParseExact(form.StartTime, "HH:mm", Iso, DateTimeStyles.None, out var startTime)
            || !TimeOnly.TryParseExact(form.EndTime, "HH:mm", Iso, DateTimeStyles.None, out var endTime))
            throw new CalendarInputException("Angiv gyldige klokkeslæt.");
        var zone = Zone(form.Zone);
        var sameZone = current is { AllDay: false } && current.Zone == form.Zone;
        var unchangedStart = sameZone && current!.Start == form.Start && current.StartTime == form.StartTime;
        var unchangedEnd = sameZone && current!.End == form.End && current.EndTime == form.EndTime;
        var from = unchangedStart ? Instant(original?["start"]) : At(start, startTime, zone);
        var to = unchangedEnd ? Instant(original?["end"]) : At(end, endTime, zone);
        if (to <= from) throw new CalendarInputException("Slut skal ligge efter start.");
        return (AsGoogle(from), AsGoogle(to));

        JsonObject AsGoogle(DateTimeOffset value) => new()
        {
            ["dateTime"] = value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", Iso), ["timeZone"] = form.Zone
        };
    }

    public static (string Start, string End, string StartTime, string EndTime) Dates(JsonObject item, string zone)
    {
        if (item["start"].Text("date") is { Length: > 0 } day)
            return (day, Date(item["end"].Text("date")).AddDays(-1).ToString("yyyy-MM-dd", Iso), "09:00", "10:00");
        var target = Zone(zone);
        var start = TimeZoneInfo.ConvertTime(Instant(item["start"]), target);
        var end = TimeZoneInfo.ConvertTime(Instant(item["end"]), target);
        return (start.ToString("yyyy-MM-dd", Iso), end.ToString("yyyy-MM-dd", Iso),
            start.ToString("HH:mm", Iso), end.ToString("HH:mm", Iso));
    }

    public static CalendarForm Read(JsonObject item, string calendar, string fallbackZone = Copenhagen)
    {
        var zone = item["start"].Text("timeZone");
        if (zone.Length == 0) zone = item["end"].Text("timeZone");
        if (zone.Length == 0) zone = fallbackZone;
        var dates = Dates(item, zone);
        var reminders = Objects(item["reminders"]?["overrides"]).ToArray();
        var (repeat, until, _) = Pattern(item);
        var guests = Objects(item["attendees"]).Where(a => !a.Flag("organizer")).ToList();
        return new CalendarForm
        {
            Calendar = calendar, Title = item.Text("summary"), AllDay = item["start"].Text("date").Length != 0,
            Start = dates.Start, End = dates.End, StartTime = dates.StartTime, EndTime = dates.EndTime, Zone = zone,
            Repeat = repeat, Until = until, Color = Colours.FirstOrDefault(c => c.Value == item.Text("colorId")).Key ?? "",
            Location = item.Text("location"), Description = item.Text("description"),
            Guests = string.Join(", ", guests.Where(a => !a.Flag("optional")).Select(a => a.Text("email"))),
            Optional = string.Join(", ", guests.Where(a => a.Flag("optional")).Select(a => a.Text("email"))),
            Notify = item["reminders"].Flag("useDefault", true) ? "default" : reminders.Length switch
            {
                0 => "none", 1 => reminders[0].Text("method"), _ => "custom"
            },
            Minutes = reminders.FirstOrDefault()?["minutes"]?.GetValue<int>() ?? 10,
            Availability = item.Text("transparency") == "transparent" ? "free" : "busy",
            Visibility = item.Text("visibility") is { Length: > 0 } visibility ? visibility : "default",
            EventStatus = item.Text("status") == "tentative" ? "tentative" : "confirmed",
            GuestInvite = item.Flag("guestsCanInviteOthers", true), GuestList = item.Flag("guestsCanSeeOtherGuests", true),
            GuestEdit = item.Flag("guestsCanModify")
        };
    }

    public static bool HasGuests(JsonObject item) => Objects(item["attendees"]).Any(a => !a.Flag("organizer"));

    public static (string Repeat, string Until, int? Count) Pattern(JsonObject item)
    {
        if (item["recurrence"] is not JsonArray lines || lines.Count == 0) return ("none", "", null);
        if (lines.Count != 1 || lines[0]?.GetValue<string>() is not { } line
            || !line.StartsWith("RRULE:FREQ=", StringComparison.Ordinal)) return ("custom", "", null);
        var parts = line[11..].Split(';');
        var rule = string.Join(';', parts.Where(p => !p.StartsWith("UNTIL=") && !p.StartsWith("COUNT=")));
        var repeat = Rules.FirstOrDefault(r => r.Value == rule).Key;
        if (repeat is null) return ("custom", "", null);
        var limit = parts.FirstOrDefault(p => p.StartsWith("UNTIL="))?[6..];
        var count = parts.FirstOrDefault(p => p.StartsWith("COUNT="))?[6..];
        string until = "";
        if (limit is not null)
        {
            if (DateTimeOffset.TryParseExact(limit, "yyyyMMdd'T'HHmmss'Z'", Iso, DateTimeStyles.AssumeUniversal, out var utc))
            {
                var zone = item["start"].Text("timeZone");
                until = TimeZoneInfo.ConvertTime(utc, Zone(zone.Length == 0 ? Copenhagen : zone)).ToString("yyyy-MM-dd", Iso);
            }
            else if (DateOnly.TryParseExact(limit, "yyyyMMdd", Iso, DateTimeStyles.None, out var date))
                until = date.ToString("yyyy-MM-dd", Iso);
            else return ("custom", "", null);
        }
        return (repeat, until, int.TryParse(count, out var number) ? number : null);
    }

    public static string Until(CalendarForm form, DateOnly end)
    {
        if (form.AllDay) return end.ToString("yyyyMMdd", Iso);
        var next = At(end.AddDays(1), TimeOnly.MinValue, Zone(form.Zone));
        return UtcRuleTime(next.AddSeconds(-1));
    }

    public static string UtcRuleTime(DateTimeOffset time) => time.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", Iso);

    public static JsonArray Rule(CalendarForm form, int? remaining = null)
    {
        if (form.Repeat == "none") return [];
        if (!Rules.TryGetValue(form.Repeat, out var rule)) throw new CalendarInputException("Gentagelsen understøttes ikke.");
        if (form.Until.Length != 0)
        {
            var until = Date(form.Until);
            if (until < Date(form.Start)) throw new CalendarInputException("Gentagelsen kan ikke slutte før startdatoen.");
            rule += ";UNTIL=" + Until(form, until);
        }
        else if (remaining is > 0) rule += ";COUNT=" + remaining.Value;
        return new JsonArray("RRULE:FREQ=" + rule);
    }

    public static JsonObject Patch(CalendarForm form, JsonObject? original = null, CalendarForm? current = null,
        bool includeRecurrence = true, int? remaining = null)
    {
        current ??= original is null ? null : Read(original, form.Calendar);
        if (string.IsNullOrWhiteSpace(form.Title) || form.Title.Length > 1024 || form.Location.Length > 1024
            || form.Description.Length > 8192)
            throw new CalendarInputException("Angiv en titel, og forkort eventuelt sted eller beskrivelse.");
        var output = new JsonObject();
        void Set<T>(string name, T value, T previous)
        {
            if (current is null || !EqualityComparer<T>.Default.Equals(value, previous)) output[name] = JsonValue.Create(value);
        }
        Set("summary", form.Title.Trim(), current?.Title);
        Set("location", form.Location, current?.Location);
        Set("description", form.Description, current?.Description);
        if (current is null || (form.Start, form.End, form.StartTime, form.EndTime, form.AllDay, form.Zone)
            != (current.Start, current.End, current.StartTime, current.EndTime, current.AllDay, current.Zone))
        {
            var (start, end) = Timing(form, original, current);
            output["start"] = start;
            output["end"] = end;
        }
        if (includeRecurrence && (current is null ? form.Repeat != "none" : (form.Repeat, form.Until) != (current.Repeat, current.Until)))
            output["recurrence"] = Rule(form, remaining);
        if (form.Color != current?.Color)
            output["colorId"] = form.Color.Length == 0 ? null : Colours.TryGetValue(form.Color, out var id)
                ? id : throw new CalendarInputException("Vælg en farve fra listen.");
        if (form.Availability is not ("free" or "busy") || form.EventStatus is not ("confirmed" or "tentative")
            || form.Visibility is not ("default" or "public" or "private" or "confidential"))
            throw new CalendarInputException("En af aftalens valgmuligheder er ugyldig.");
        if (form.Availability != current?.Availability)
            output["transparency"] = form.Availability == "free" ? "transparent" : "opaque";
        Set("visibility", form.Visibility, current?.Visibility);
        Set("status", form.EventStatus, current?.EventStatus);
        if (current is null || form.GuestInvite != current.GuestInvite) output["guestsCanInviteOthers"] = form.GuestInvite;
        if (current is null || form.GuestList != current.GuestList) output["guestsCanSeeOtherGuests"] = form.GuestList;
        if (current is null || form.GuestEdit != current.GuestEdit) output["guestsCanModify"] = form.GuestEdit;
        if (form.Notify != current?.Notify || (form.Notify is "popup" or "email" && form.Minutes != current?.Minutes))
        {
            if (form.Notify is not ("default" or "none" or "popup" or "email") || form.Minutes is < 0 or > 40320)
                throw new CalendarInputException("Påmindelsen er ugyldig.");
            var reminders = new JsonObject { ["useDefault"] = form.Notify == "default" };
            if (form.Notify != "default") reminders["overrides"] = form.Notify == "none" ? new JsonArray() :
                new JsonArray(new JsonObject { ["method"] = form.Notify, ["minutes"] = form.Minutes });
            output["reminders"] = reminders;
        }
        if (form.Guests != current?.Guests || form.Optional != current?.Optional)
        {
            if (original.Flag("attendeesOmitted")) throw new CalendarInputException("Den fulde gæsteliste kunne ikke hentes.");
            var attendees = Objects(original?["attendees"]).ToLookup(a => a.Text("email"), StringComparer.OrdinalIgnoreCase);
            var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new JsonArray();
            Add(form.Guests, false);
            Add(form.Optional, true);
            foreach (var organiser in attendees.SelectMany(a => a).Where(a => a.Flag("organizer") && !emails.Contains(a.Text("email"))))
                list.Add(organiser.DeepClone());
            output["attendees"] = list;

            void Add(string input, bool optional)
            {
                foreach (var email in input.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!MailAddress.TryCreate(email, out var address) || address.Address != email || !emails.Add(email))
                        throw new CalendarInputException("Angiv forskellige, gyldige e-mailadresser adskilt af komma.");
                    var entry = attendees[email].FirstOrDefault()?.DeepClone().AsObject() ?? new JsonObject { ["email"] = email };
                    entry["optional"] = optional;
                    list.Add(entry);
                }
            }
        }
        return output;
    }

    public static JsonObject CopyForSplit(JsonObject master)
    {
        var copy = new JsonObject();
        foreach (var property in PropertyCopies)
            if (master.TryGetPropertyValue(property, out var value)) copy[property] = value?.DeepClone();
        return copy;
    }
}
