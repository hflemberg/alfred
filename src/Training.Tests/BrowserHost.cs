using Microsoft.EntityFrameworkCore;

// The Træning page over a throwaway LocalDB database.
static class BrowserHost
{
    public static async Task Run(string connection, string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();
        builder.Configuration["Alfred:Database"] = connection;
        builder.Services.AddAlfredData(builder.Configuration, cloud: false);
        var app = builder.Build();
        app.UseOwnerGuard(azure: false, local: true, owner: null);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync())
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }
        app.MapSections();
        // Only here: each browser test starts from the same synthetic training, or from none.
        app.MapPost("/test/reset", async (IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
        {
            await Clear(factory, ct);
            await Seed(factory, ct);
        });
        app.MapPost("/test/empty", async (IDbContextFactory<AlfredDb> factory, CancellationToken ct) => await Clear(factory, ct));
        await app.RunAsync("http://127.0.0.1:53252");
    }

    static async Task Clear(IDbContextFactory<AlfredDb> factory, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.WorkoutExercises.ExecuteDeleteAsync(ct);
        await db.Workouts.ExecuteDeleteAsync(ct);
        await db.TemplateExercises.ExecuteDeleteAsync(ct);
        await db.WorkoutTemplates.ExecuteDeleteAsync(ct);
        await db.Exercises.Where(x => x.Own).ExecuteDeleteAsync(ct);
        // The built-in ones may have been renamed or deleted by a test.
        for (var i = 0; i < TrainingModel.Builtin.Length; i++)
        {
            var (id, (name, side)) = ((long)i + 1, TrainingModel.Builtin[i]);
            await db.Exercises.Where(x => x.ExerciseId == id)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Name, name).SetProperty(x => x.Side, side).SetProperty(x => x.Deleted, false), ct);
        }
    }

    // The sessions of the mockup: two templates and ten sessions, rising towards the app's day, 19 December 2026.
    static async Task Seed(IDbContextFactory<AlfredDb> factory, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        async Task Template(string name, (long Exercise, int Sets, int Reps, decimal Weight, decimal[] Back)[] items, string[] dates,
            Dictionary<(long, int), (int Reps, int[]? Did)> other)
        {
            var template = db.WorkoutTemplates.Add(new() { Name = name }).Entity;
            await db.SaveChangesAsync(ct);
            db.TemplateExercises.AddRange(items.Select((x, i) => new TemplateExercise
            { WorkoutTemplateId = template.WorkoutTemplateId, ExerciseId = x.Exercise, Position = i, Sets = x.Sets, Reps = x.Reps, Weight = x.Weight }));
            for (var n = 0; n < dates.Length; n++)
            {
                var workout = db.Workouts.Add(new() { Date = DateOnly.ParseExact(dates[n], "yyyy-MM-dd"), Name = name, WorkoutTemplateId = template.WorkoutTemplateId }).Entity;
                await db.SaveChangesAsync(ct);
                db.WorkoutExercises.AddRange(items.Select((x, i) =>
                {
                    var (reps, did) = other.TryGetValue((x.Exercise, n), out var found) ? found : (x.Reps, null);
                    var weight = x.Weight - x.Back.ElementAtOrDefault(n);
                    return new WorkoutExercise
                    {
                        WorkoutId = workout.WorkoutId, ExerciseId = x.Exercise, Position = i, Sets = x.Sets, Reps = reps, Weight = weight,
                        Used = weight, Did = string.Join(',', did ?? [.. Enumerable.Repeat(reps, x.Sets)]), Done = true
                    };
                }));
            }
            await db.SaveChangesAsync(ct);
        }
        await Template("Helkrop A",
        [
            (3, 3, 8, 72.5m, [7.5m, 5, 5, 2.5m, 2.5m]), (5, 3, 5, 95, [10, 7.5m, 5, 5, 2.5m]), (2, 3, 10, 55, [5, 5, 2.5m, 2.5m]),
            (1, 3, 10, 50, [5, 2.5m, 2.5m, 2.5m]), (4, 3, 10, 18, [2, 2, 2]), (8, 3, 12, 40, [5, 5, 2.5m])
        ], ["2026-11-30", "2026-12-03", "2026-12-07", "2026-12-10", "2026-12-14", "2026-12-16"],
            new() { [(3, 1)] = (8, [8, 8, 6]) });
        await Template("Helkrop B",
        [
            (9, 3, 5, 100, [10, 7.5m, 2.5m]), (6, 3, 8, 145, [5]), (7, 3, 12, 45, [5, 2.5m]), (10, 3, 10, 30, [2.5m, 2.5m]), (11, 3, 12, 27.5m, [2.5m])
        ], ["2026-12-01", "2026-12-05", "2026-12-09", "2026-12-12"],
            new() { [(6, 0)] = (10, null), [(6, 1)] = (6, null), [(6, 2)] = (8, [8, 7, 6]) });
    }
}

sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 12, 19, 8, 0, 0, TimeSpan.Zero);
}
