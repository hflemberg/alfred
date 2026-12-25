using System.Text.Json.Nodes;
using Alfred.Calendar;

public static class CalendarChecks
{
    public static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    public static void Fields()
    {
        CalendarForm form = new() { Title = "Prøve", Start = "2026-03-29", End = "2026-03-29",
            StartTime = "02:30", EndTime = "03:30" };
        try { EventFields.Timing(form); throw new Exception("Spring gap was accepted."); }
        catch (CalendarInputException) { }
        var after = EventFields.Timing(form with { StartTime = "03:00", EndTime = "04:00" });
        Check(after.Start.Text("dateTime").EndsWith("+02:00"), "Summer offset.");
        var autumn = EventFields.Timing(form with { Start = "2026-10-25", End = "2026-10-25",
            EndTime = "03:30" });
        Check(autumn.Start.Text("dateTime").EndsWith("+02:00") && autumn.End.Text("dateTime").EndsWith("+01:00"),
            "Autumn overlap uses the earlier instant for new times.");
        var all = EventFields.Timing(form with { AllDay = true });
        Check(all.End.Text("date") == "2026-03-30", "All-day end is exclusive.");

        var original = JsonNode.Parse("""
            {"summary":"Prøve","attendees":[{"email":"guest@example.test","responseStatus":"accepted","comment":"Synthetic"}],
             "conferenceData":{"conferenceId":"synthetic"},"attachments":[{"fileUrl":"https://example.test/attachment"}],
             "start":{"dateTime":"2026-03-29T03:00:00+02:00","timeZone":"Europe/Copenhagen"},
             "end":{"dateTime":"2026-03-29T04:00:00+02:00","timeZone":"Europe/Copenhagen"}}
            """)!.AsObject();
        var current = EventFields.Read(original, "owner");
        var patch = EventFields.Patch(current with { Title = "Ændret" }, original);
        Check(patch.Count == 1 && patch.Text("summary") == "Ændret", "Untouched Google fields must be omitted.");
        patch = EventFields.Patch(current with { Guests = "guest@example.test, new@example.test" }, original);
        Check(patch["attendees"]![0]!.Text("responseStatus") == "accepted", "RSVP survives a changed guest list.");
        Check(patch["attendees"]![0]!.Text("comment") == "Synthetic", "Guest metadata survives.");
    }
}
