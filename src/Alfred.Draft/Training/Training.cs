using Microsoft.EntityFrameworkCore;

// The strength training of the Træning page: the exercises, the templates and the sessions. A session keeps the target
// it was made with and what was actually lifted, so later changes of a target rewrite nothing.

public class Exercise
{
    public long ExerciseId { get; set; }
    public string Name { get; set; } = "";
    // What one weight counts for when the exercise is unilateral: "hånd", "arm" or "ben". Empty: the weight in total.
    public string Side { get; set; } = "";
    public bool Own { get; set; }
    // A deleted exercise is no longer offered, but sessions that have it still show it.
    public bool Deleted { get; set; }
}

public class WorkoutTemplate
{
    public long WorkoutTemplateId { get; set; }
    public string Name { get; set; } = "";
}

public class TemplateExercise
{
    public long WorkoutTemplateId { get; set; }
    public long ExerciseId { get; set; }
    public int Position { get; set; }
    public int Sets { get; set; }
    public int Reps { get; set; }
    public decimal Weight { get; set; }
}

// One visit to the gym. The name is the template's name when the session was made.
public class Workout
{
    public long WorkoutId { get; set; }
    public DateOnly Date { get; set; }
    public string Name { get; set; } = "";
    public long? WorkoutTemplateId { get; set; }
}

public class WorkoutExercise
{
    public long WorkoutId { get; set; }
    public long ExerciseId { get; set; }
    public int Position { get; set; }
    // The target of the session.
    public int Sets { get; set; }
    public int Reps { get; set; }
    public decimal Weight { get; set; }
    // What was lifted, and the repetitions done in each set, as "8,8,6".
    public decimal Used { get; set; }
    public string Did { get; set; } = "";
    public bool Done { get; set; }
    // The next target was set from this session, so a weight typed afterwards does not replace it.
    public bool NewGoal { get; set; }
}

public static class TrainingModel
{
    // The built-in catalogue. The ids are fixed, and own exercises get later ones. The owner may edit these rows, so
    // a changed name or side here must not come with a migration that writes over them.
    public static readonly (string Name, string Side)[] Builtin =
    [
        ("Lat pulldown", ""), ("Siddende roning", ""), ("Bænkpres", ""), ("Skulderpres med håndvægte", "hånd"),
        ("Front squat", ""), ("Benpres", ""), ("Ben-ekstension", ""), ("Siddende ben-curl", ""), ("Dødløft", ""),
        ("Biceps curl", ""), ("Triceps pushdown", "")
    ];

    public static void Configure(ModelBuilder model)
    {
        model.Entity<Exercise>(e =>
        {
            e.ToTable("Exercise");
            e.HasKey(x => x.ExerciseId);
            e.Property(x => x.Name).HasMaxLength(40);
            e.Property(x => x.Side).HasMaxLength(5);
            e.HasIndex(x => x.Name).IsUnique().HasFilter("[Deleted] = 0");
            e.HasData(Builtin.Select((x, i) => new Exercise { ExerciseId = i + 1, Name = x.Name, Side = x.Side }));
        });
        model.Entity<WorkoutTemplate>(e =>
        {
            e.ToTable("WorkoutTemplate");
            e.HasKey(x => x.WorkoutTemplateId);
            e.Property(x => x.Name).HasMaxLength(40);
            e.HasIndex(x => x.Name).IsUnique();
        });
        model.Entity<TemplateExercise>(e =>
        {
            e.ToTable("TemplateExercise");
            e.HasKey(x => new { x.WorkoutTemplateId, x.ExerciseId });
            e.HasOne<WorkoutTemplate>().WithMany().HasForeignKey(x => x.WorkoutTemplateId);
            e.HasOne<Exercise>().WithMany().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Workout>(e =>
        {
            e.ToTable("Workout");
            e.HasKey(x => x.WorkoutId);
            e.Property(x => x.Name).HasMaxLength(40);
            e.HasOne<WorkoutTemplate>().WithMany().HasForeignKey(x => x.WorkoutTemplateId);
        });
        model.Entity<WorkoutExercise>(e =>
        {
            e.ToTable("WorkoutExercise");
            e.HasKey(x => new { x.WorkoutId, x.ExerciseId });
            e.HasOne<Workout>().WithMany().HasForeignKey(x => x.WorkoutId);
            e.HasOne<Exercise>().WithMany().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
