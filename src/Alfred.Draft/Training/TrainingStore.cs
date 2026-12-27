using Microsoft.EntityFrameworkCore;

public sealed record ItemInput(long Exercise, int Sets, int Reps, decimal Weight);
public sealed record TemplateInput(long? Id, string? Name, List<ItemInput>? Items);
public sealed record ExerciseInput(long? Id, string? Name, string? Side);
public sealed record SessionInput(long Template, string? Date);
public sealed record EntryInput(decimal? Used, List<int>? Did, bool? Done);
public sealed record TargetInput(int Sets, int Reps, decimal Weight);

public sealed record ExerciseView(long Id, string Name, string Side, bool Own, bool Deleted);
public sealed record ItemView(long Id, int Sets, int Reps, decimal Weight);
public sealed record TemplateView(long Id, string Name, List<ItemView> Items);
public sealed record EntryView(long Id, int Sets, int Reps, decimal Weight, decimal Used, int[] Did, bool Done, bool NewGoal);
public sealed record SessionView(long Id, string Date, string Name, long? Template, List<EntryView> Items);
public sealed record TrainingView(string Today, List<ExerciseView> Exercises, List<TemplateView> Templates, List<SessionView> Sessions);

// Why nothing was changed, and the status that says so. Id is the row a successful change made.
public sealed record TrainingResult(string? Error = null, int Status = 200, long Id = 0)
{
    public static TrainingResult Refused(string error, int status = 400) => new(error, status);
    public static readonly TrainingResult Gone = new("Findes ikke længere. Genindlæs siden.", 404);
}

// The rules of the Træning page. Every change is one save, so it happens completely or not at all.
public class TrainingStore(IDbContextFactory<AlfredDb> factory)
{
    static readonly string[] Sides = ["", "hånd", "arm", "ben"];
    const string Numbers = "Sæt og gentagelser skal være hele tal fra 1 til 99, vægten et tal fra 0 til 999.";

    static bool IsWeight(decimal n) => n is >= 0 and <= 999 && decimal.Round(n, 2) == n;
    static bool IsCount(int n) => n is >= 1 and <= 99;
    static int[] Reps(string did) => [.. did.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];

    // Two saves that happen together or not at all. A retried connection fault starts them from the beginning.
    static Task InTransaction(AlfredDb db, Func<Task> saves, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await saves();
            await transaction.CommitAsync(ct);
        });

    public async Task<TrainingView> State(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var exercises = await db.Exercises.AsNoTracking().OrderBy(x => x.ExerciseId).ToListAsync(ct);
        var templates = await db.WorkoutTemplates.AsNoTracking().ToListAsync(ct);
        var items = (await db.TemplateExercises.AsNoTracking().OrderBy(x => x.Position).ToListAsync(ct)).ToLookup(x => x.WorkoutTemplateId);
        var workouts = await db.Workouts.AsNoTracking().ToListAsync(ct);
        var entries = (await db.WorkoutExercises.AsNoTracking().OrderBy(x => x.Position).ToListAsync(ct)).ToLookup(x => x.WorkoutId);
        return new(Shell.Now.ToString("yyyy-MM-dd"),
            [.. exercises.Select(x => new ExerciseView(x.ExerciseId, x.Name, x.Side, x.Own, x.Deleted))],
            [.. templates.Select(t => new TemplateView(t.WorkoutTemplateId, t.Name,
                [.. items[t.WorkoutTemplateId].Select(i => new ItemView(i.ExerciseId, i.Sets, i.Reps, i.Weight))]))],
            [.. workouts.Select(w => new SessionView(w.WorkoutId, w.Date.ToString("yyyy-MM-dd"), w.Name, w.WorkoutTemplateId,
                [.. entries[w.WorkoutId].Select(e => new EntryView(e.ExerciseId, e.Sets, e.Reps, e.Weight, e.Used, Reps(e.Did), e.Done, e.NewGoal))]))]);
    }

    public async Task<TrainingResult> SaveTemplate(TemplateInput input, CancellationToken ct)
    {
        var name = input.Name?.Trim() ?? "";
        var items = input.Items ?? [];
        if (name.Length is 0 or > 40) return TrainingResult.Refused("Giv skabelonen et navn.");
        if (items.Count == 0) return TrainingResult.Refused("Tilføj mindst én øvelse.");
        if (items.Any(x => x == null || !IsCount(x.Sets) || !IsCount(x.Reps) || !IsWeight(x.Weight))) return TrainingResult.Refused(Numbers);
        if (items.Select(x => x.Exercise).Distinct().Count() != items.Count) return TrainingResult.Refused("En øvelse kan kun stå én gang.");

        await using var db = await factory.CreateDbContextAsync(ct);
        var wanted = items.Select(x => x.Exercise).ToList();
        if (await db.Exercises.CountAsync(x => wanted.Contains(x.ExerciseId) && !x.Deleted, ct) != wanted.Count)
            return TrainingResult.Gone;
        if (await db.WorkoutTemplates.AnyAsync(t => t.Name == name && t.WorkoutTemplateId != (input.Id ?? 0), ct))
            return TrainingResult.Refused("Der er allerede en skabelon med det navn.");
        var template = new WorkoutTemplate { Name = name };
        if (input.Id is { } id)
        {
            var found = await db.WorkoutTemplates.FindAsync([id], ct);
            if (found == null) return TrainingResult.Gone;
            template = found;
            template.Name = name;
        }

        var old = input.Id == null ? [] : await db.TemplateExercises.Where(x => x.WorkoutTemplateId == input.Id).ToListAsync(ct);
        db.TemplateExercises.RemoveRange(old.Where(x => !wanted.Contains(x.ExerciseId)));
        var added = new List<TemplateExercise>();
        for (var i = 0; i < items.Count; i++)
        {
            var row = old.FirstOrDefault(x => x.ExerciseId == items[i].Exercise);
            if (row == null) added.Add(row = new() { ExerciseId = items[i].Exercise });
            (row.Position, row.Sets, row.Reps, row.Weight) = (i, items[i].Sets, items[i].Reps, items[i].Weight);
        }
        void Add()
        {
            foreach (var row in added) row.WorkoutTemplateId = template.WorkoutTemplateId;
            db.TemplateExercises.AddRange(added);
        }
        if (input.Id != null)
        {
            Add();
            await db.SaveChangesAsync(ct);
        }
        // A new template needs its id before its rows can name it.
        else await InTransaction(db, async () =>
        {
            template.WorkoutTemplateId = 0;
            db.WorkoutTemplates.Add(template);
            await db.SaveChangesAsync(ct);
            Add();
            await db.SaveChangesAsync(ct);
        }, ct);
        return new(Id: template.WorkoutTemplateId);
    }

    public async Task<TrainingResult> RemoveTemplate(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var template = await db.WorkoutTemplates.FindAsync([id], ct);
        if (template == null) return TrainingResult.Gone;
        // Old sessions stay, no longer tied to a template.
        foreach (var workout in await db.Workouts.Where(x => x.WorkoutTemplateId == id).ToListAsync(ct)) workout.WorkoutTemplateId = null;
        db.TemplateExercises.RemoveRange(await db.TemplateExercises.Where(x => x.WorkoutTemplateId == id).ToListAsync(ct));
        db.WorkoutTemplates.Remove(template);
        await db.SaveChangesAsync(ct);
        return new();
    }

    public async Task<TrainingResult> AddSession(SessionInput input, CancellationToken ct)
    {
        if (!DateOnly.TryParseExact(input.Date, "yyyy-MM-dd", out var date)) return TrainingResult.Refused("Skriv datoen som dd-mm-åååå.");
        await using var db = await factory.CreateDbContextAsync(ct);
        var template = await db.WorkoutTemplates.FindAsync([input.Template], ct);
        if (template == null) return TrainingResult.Gone;
        var items = await db.TemplateExercises.AsNoTracking().Where(x => x.WorkoutTemplateId == input.Template)
            .OrderBy(x => x.Position).ToListAsync(ct);
        if (items.Count == 0) return TrainingResult.Refused("Skabelonen har ingen øvelser.");
        var workout = new Workout { Date = date, Name = template.Name, WorkoutTemplateId = template.WorkoutTemplateId };
        await InTransaction(db, async () =>
        {
            workout.WorkoutId = 0;
            db.Workouts.Add(workout);
            await db.SaveChangesAsync(ct);
            db.WorkoutExercises.AddRange(items.Select((x, i) => new WorkoutExercise
            {
                WorkoutId = workout.WorkoutId, ExerciseId = x.ExerciseId, Position = i, Sets = x.Sets, Reps = x.Reps,
                Weight = x.Weight, Used = x.Weight, Did = string.Join(',', Enumerable.Repeat(x.Reps, x.Sets))
            }));
            await db.SaveChangesAsync(ct);
        }, ct);
        return new(Id: workout.WorkoutId);
    }

    public async Task<TrainingResult> RemoveSession(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var workout = await db.Workouts.FindAsync([id], ct);
        if (workout == null) return TrainingResult.Gone;
        db.WorkoutExercises.RemoveRange(await db.WorkoutExercises.Where(x => x.WorkoutId == id).ToListAsync(ct));
        db.Workouts.Remove(workout);
        await db.SaveChangesAsync(ct);
        return new();
    }

    // What was lifted in one exercise of a session, and its tick. A new weight is also the target from now on,
    // unless the next target was set from this session.
    public async Task<TrainingResult> Record(long session, long exercise, EntryInput input, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var entry = await db.WorkoutExercises.FindAsync([session, exercise], ct);
        if (entry == null) return TrainingResult.Gone;
        if (input.Used is { } weight && !IsWeight(weight)) return TrainingResult.Refused("Vægten skal være et tal fra 0 til 999.");
        if (input.Did is { } did && (did.Count != entry.Sets || did.Any(n => n is < 0 or > 99)))
            return TrainingResult.Refused("Gentagelser skal være hele tal fra 0 til 99.");
        var changed = input.Used is { } used && used != entry.Used
            || input.Did is { } reps && !reps.SequenceEqual(Reps(entry.Did));
        // A ticked exercise is locked until the tick is taken away.
        if (entry.Done && input.Done != false && changed) return TrainingResult.Refused("Øvelsen er udført. Fortryd for at rette.", 409);
        if (input.Used is { } lifted && lifted != entry.Used)
        {
            entry.Used = lifted;
            var workout = await db.Workouts.FindAsync([session], ct);
            if (!entry.NewGoal && workout?.WorkoutTemplateId is { } template
                && await db.TemplateExercises.FindAsync([template, exercise], ct) is { } target)
                target.Weight = lifted;
        }
        if (input.Did != null) entry.Did = string.Join(',', input.Did);
        entry.Done = input.Done ?? entry.Done;
        await db.SaveChangesAsync(ct);
        return new();
    }

    // The target from the next session on, set from the exercise in the gym. The session keeps its own.
    public async Task<TrainingResult> SetTarget(long session, long exercise, TargetInput input, CancellationToken ct)
    {
        if (!IsCount(input.Sets) || !IsCount(input.Reps) || !IsWeight(input.Weight)) return TrainingResult.Refused(Numbers);
        await using var db = await factory.CreateDbContextAsync(ct);
        var entry = await db.WorkoutExercises.FindAsync([session, exercise], ct);
        var workout = await db.Workouts.FindAsync([session], ct);
        var target = workout?.WorkoutTemplateId is { } template
            ? await db.TemplateExercises.FindAsync([template, exercise], ct) : null;
        if (entry == null || target == null) return TrainingResult.Gone;
        (target.Sets, target.Reps, target.Weight) = (input.Sets, input.Reps, input.Weight);
        entry.NewGoal = true;
        await db.SaveChangesAsync(ct);
        return new();
    }

    public async Task<TrainingResult> SaveExercise(ExerciseInput input, CancellationToken ct)
    {
        var name = input.Name?.Trim() ?? "";
        var side = input.Side ?? "";
        if (name.Length is 0 or > 40) return TrainingResult.Refused("Giv øvelsen et navn.");
        if (!Sides.Contains(side)) return TrainingResult.Refused("Vælg hvad vægten gælder for.");
        await using var db = await factory.CreateDbContextAsync(ct);
        Exercise? exercise = null;
        if (input.Id is { } id)
        {
            exercise = await db.Exercises.FindAsync([id], ct);
            if (exercise == null || exercise.Deleted || !exercise.Own) return TrainingResult.Gone;
            // Weights that were lifted must not change meaning.
            if (side != exercise.Side && await db.WorkoutExercises.AnyAsync(x => x.ExerciseId == id && x.Done, ct))
                return TrainingResult.Refused("Kan ikke ændres, når øvelsen er trænet.");
        }
        if (await db.Exercises.AnyAsync(x => !x.Deleted && x.Name == name && x.ExerciseId != (input.Id ?? 0), ct))
            return TrainingResult.Refused("Der er allerede en øvelse med det navn.");
        exercise ??= db.Exercises.Add(new() { Own = true }).Entity;
        (exercise.Name, exercise.Side) = (name, side);
        await db.SaveChangesAsync(ct);
        return new(Id: exercise.ExerciseId);
    }

    // It leaves the templates. Sessions, recorded or planned, keep it.
    public async Task<TrainingResult> RemoveExercise(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var exercise = await db.Exercises.FindAsync([id], ct);
        if (exercise == null || exercise.Deleted || !exercise.Own) return TrainingResult.Gone;
        exercise.Deleted = true;
        db.TemplateExercises.RemoveRange(await db.TemplateExercises.Where(x => x.ExerciseId == id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        return new();
    }
}
