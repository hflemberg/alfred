using Microsoft.EntityFrameworkCore;

// Training rules against SQL Server LocalDB. Synthetic data only.
// --browser serves the Træning page with synthetic sessions for design/tests/training.live.js.
static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
{ if (!result) throw new Exception("Training check failed: " + check); }

var browser = args.Contains("--browser");
var name = browser ? "AlfredTrainingBrowser" : "AlfredTraining_" + Guid.NewGuid().ToString("N");
var connection = $@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true";
Shell.Clock = new FixedClock();

if (browser)
{
    await BrowserHost.Run(connection, [.. args.Where(a => a != "--browser")]);
    return;
}

var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Alfred:Database"] = connection }).Build();
var services = new ServiceCollection();
services.AddLogging();
services.AddAlfredData(settings, cloud: false);
await using var provider = services.BuildServiceProvider();
var factory = provider.GetRequiredService<IDbContextFactory<AlfredDb>>();
AlfredDb Db() => factory.CreateDbContext();
var store = new TrainingStore(factory);
Task<TrainingView> State() => store.State(default);
async Task<long> Done(Task<TrainingResult> task) { var result = await task; Require(result.Error == null); return result.Id; }

try
{
    await using (var db = Db()) await db.Database.MigrateAsync();

    // Nothing is made up: a new database has the catalogue and nothing else.
    var state = await State();
    Require(state.Exercises.Count == 11 && state.Exercises.All(x => !x.Own && !x.Deleted));
    Require(state.Templates.Count == 0 && state.Sessions.Count == 0 && state.Today == "2026-12-19");

    // Own exercises.
    Require((await store.SaveExercise(new(null, " ", ""), default)).Error == "Giv øvelsen et navn.");
    Require((await store.SaveExercise(new(null, "bænkpres", ""), default)).Error == "Der er allerede en øvelse med det navn.");
    Require((await store.SaveExercise(new(null, "Split squat", "fod"), default)).Error != null);
    var squat = await Done(store.SaveExercise(new(null, "Split squat", "ben"), default));
    Require(squat > 11);
    // A built-in exercise is edited like an own one and keeps being built-in.
    Require(await Done(store.SaveExercise(new(6, "Skrå benpres", "ben"), default)) == 6);
    Require((await store.SaveExercise(new(6, "bænkpres", "ben"), default)).Error == "Der er allerede en øvelse med det navn.");
    await using (var db = Db()) await db.Database.MigrateAsync();
    Require((await State()).Exercises.Single(x => x.Id == 6) is { Name: "Skrå benpres", Side: "ben", Own: false });

    // Templates.
    Require((await store.SaveTemplate(new(null, "", [new(3, 3, 8, 70)]), default)).Error == "Giv skabelonen et navn.");
    Require((await store.SaveTemplate(new(null, "A", []), default)).Error == "Tilføj mindst én øvelse.");
    foreach (ItemInput bad in new ItemInput[] { new(3, 0, 8, 70), new(3, 3, 100, 70), new(3, 3, 8, -1), new(3, 3, 8, 1000), new(3, 3, 8, 1.234m) })
        Require((await store.SaveTemplate(new(null, "A", [bad]), default)).Error != null);
    Require((await store.SaveTemplate(new(null, "A", [new(3, 3, 8, 70), new(3, 3, 8, 70)]), default)).Error != null);
    Require((await store.SaveTemplate(new(null, "A", [new(999, 3, 8, 70)]), default)).Status == 404);
    Require((await State()).Templates.Count == 0);
    var template = await Done(store.SaveTemplate(new(null, "A", [new(3, 3, 8, 72.5m), new(squat, 2, 10, 12.5m)]), default));
    Require((await store.SaveTemplate(new(null, "a", [new(3, 3, 8, 70)]), default)).Error == "Der er allerede en skabelon med det navn.");
    await Done(store.SaveTemplate(new(template, "A", [new(squat, 2, 10, 12.5m), new(3, 3, 8, 72.5m), new(1, 3, 10, 50)]), default));
    state = await State();
    Require(state.Templates.Single().Items.Select(x => x.Id).SequenceEqual([squat, 3, 1]));

    // A session takes the targets; what is lifted moves the target, fewer repetitions do not.
    Require((await store.AddSession(new(template, "19-12-2026"), default)).Error != null);
    Require((await store.AddSession(new(999, "2026-12-19"), default)).Status == 404);
    var session = await Done(store.AddSession(new(template, "2026-12-19"), default));
    var entry = (await State()).Sessions.Single().Items.Single(x => x.Id == 3);
    Require(entry is { Used: 72.5m, Done: false, Sets: 3 } && entry.Did.SequenceEqual([8, 8, 8]));
    Require((await store.Record(session, 3, new(1000, null, null), default)).Error != null);
    Require((await store.Record(session, 3, new(null, [8, 8], null), default)).Error != null);
    Require((await store.Record(session, 3, new(null, [8, 8, 100], null), default)).Error != null);
    await Done(store.Record(session, 3, new(75, null, null), default));
    await Done(store.Record(session, 3, new(null, [8, 8, 6], null), default));
    await Done(store.Record(session, 3, new(75, [8, 8, 6], true), default));
    state = await State();
    var target = state.Templates.Single().Items.Single(x => x.Id == 3);
    Require(target is { Weight: 75m, Reps: 8 });
    Require(state.Sessions.Single().Items.Single(x => x.Id == 3) is { Used: 75m, Weight: 72.5m, Done: true });
    Require((await store.Record(session, 3, new(80, null, null), default)).Status == 409);
    Require((await store.Record(session, 3, new(null, [8, 8, 8], null), default)).Status == 409);

    // A new target applies next time, and a weight typed afterwards does not replace it.
    Require((await store.SetTarget(session, 3, new(0, 6, 80), default)).Error != null);
    await Done(store.SetTarget(session, 3, new(4, 6, 80), default));
    await Done(store.Record(session, 3, new(null, null, false), default));
    await Done(store.Record(session, 3, new(70, null, true), default));
    state = await State();
    Require(state.Templates.Single().Items.Single(x => x.Id == 3) is { Weight: 80m, Sets: 4, Reps: 6 });
    Require(state.Sessions.Single().Items.Single(x => x.Id == 3) is { Used: 70m, Weight: 72.5m, Sets: 3, NewGoal: true });

    // A trained exercise keeps what its weight counts for.
    await Done(store.Record(session, squat, new(null, null, true), default));
    Require((await store.SaveExercise(new(squat, "Split squat", "arm"), default)).Error == "Kan ikke ændres, når øvelsen er trænet.");
    await Done(store.SaveExercise(new(squat, "Bulgarsk squat", "ben"), default));

    // The same for a built-in one: a new name follows templates and sessions, the trained weight keeps its meaning.
    Require((await store.SaveExercise(new(3, "Bænkpres", "arm"), default)).Error == "Kan ikke ændres, når øvelsen er trænet.");
    await Done(store.SaveExercise(new(3, "Skrå bænkpres", ""), default));
    state = await State();
    Require(state.Exercises.Single(x => x.Id == 3).Name == "Skrå bænkpres" && state.Templates.Single().Items.Any(x => x.Id == 3)
        && state.Sessions.Single().Items.Single(x => x.Id == 3) is { Used: 70m, Done: true });

    // A deleted exercise leaves templates, stays in sessions, and frees its name.
    await Done(store.RemoveExercise(squat, default));
    state = await State();
    Require(state.Exercises.Single(x => x.Id == squat).Deleted);
    Require(state.Templates.Single().Items.All(x => x.Id != squat));
    Require(state.Sessions.Single().Items.Any(x => x.Id == squat));
    await Done(store.SaveExercise(new(null, "Bulgarsk squat", ""), default));

    // A built-in one is deleted the same way, and stays deleted when the database is migrated again.
    await Done(store.RemoveExercise(3, default));
    await using (var db = Db()) await db.Database.MigrateAsync();
    state = await State();
    Require(state.Exercises.Single(x => x.Id == 3) is { Deleted: true, Own: false, Name: "Skrå bænkpres" });
    Require(state.Templates.Single().Items.All(x => x.Id != 3) && state.Sessions.Single().Items.Any(x => x.Id == 3));
    Require((await store.RemoveExercise(3, default)).Status == 404);
    Require((await store.SaveExercise(new(3, "Andet", ""), default)).Status == 404);
    await Done(store.SaveExercise(new(null, "Skrå bænkpres", ""), default));
    // A template left without exercises stays, and makes no session until one is added.
    var lone = await Done(store.SaveTemplate(new(null, "B", [new(7, 3, 8, 20)]), default));
    await Done(store.RemoveExercise(7, default));
    Require((await State()).Templates.Single(x => x.Id == lone).Items.Count == 0);
    Require((await store.AddSession(new(lone, "2026-12-19"), default)).Error == "Skabelonen har ingen øvelser.");
    await Done(store.RemoveTemplate(lone, default));

    // A deleted template keeps its sessions; a deleted session is gone with its numbers.
    await Done(store.RemoveTemplate(template, default));
    state = await State();
    Require(state.Templates.Count == 0 && state.Sessions.Single() is { Template: null, Name: "A" });
    await Done(store.Record(session, 1, new(55, null, null), default));
    Require((await store.SetTarget(session, 1, new(3, 8, 55), default)).Status == 404);
    await Done(store.RemoveSession(session, default));
    Require((await store.RemoveSession(session, default)).Status == 404);
    await using (var db = Db()) Require(!await db.WorkoutExercises.AnyAsync() && !await db.TemplateExercises.AnyAsync());

    Console.WriteLine("Training checks passed.");
}
finally
{
    await using var db = Db();
    await db.Database.EnsureDeletedAsync();
}
