using ImageMagick;
using Microsoft.EntityFrameworkCore;

// One common cause must not spend the month's pages, and one bad file must not hold up the others.
static class ResilienceChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Receipt resilience check failed: " + check); }

    public static async Task Run(HttpClient client, IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline,
        DocumentAnalyzer analyzer, ReceiptOptions options, FakeDrive drive, FakeAnalyzer azure, Func<Task> reset)
    {
        AlfredDb Db() => factory.CreateDbContext();
        var failures = new List<string>();
        async Task Check(string name, Func<Task> check)
        {
            await reset(); options.Enabled = true;
            try { await check(); }
            catch (Exception e) { failures.Add(name + ": " + e.Message); }
        }
        // A restart forgets everything held in memory.
        async Task Round() { analyzer.Resume(); pipeline.Resume(); await pipeline.RunAutomatic(default); }
        async Task Age(TimeSpan by)
        {
            await using var db = Db();
            await db.Database.ExecuteSqlRawAsync("UPDATE ReceiptSubmission SET SubmittedUtc = DATEADD(minute, {0}, SubmittedUtc)",
                -(int)by.TotalMinutes);
        }
        async Task<int> Count(string status)
        {
            await using var db = Db();
            return await db.ReceiptImages.CountAsync(i => i.Status == status);
        }
        async Task Sql(string sql)
        {
            await using var db = Db();
            await db.Database.ExecuteSqlRawAsync(sql);
        }

        // Every way an accepted request can be lost: at most two, then a longer and longer wait that survives restarts.
        foreach (var (name, fail, repair) in new (string, Func<Task>, Func<Task>)[]
        {
            ("status failed", () => { azure.FailNext = 1000; return Task.CompletedTask; }, () => { azure.FailNext = 0; return Task.CompletedTask; }),
            ("poll timeout", () => { azure.RunningPolls = int.MaxValue; return Task.CompletedTask; }, () => { azure.RunningPolls = 0; return Task.CompletedTask; }),
            ("poll 400", () => { azure.PollStatus = System.Net.HttpStatusCode.BadRequest; return Task.CompletedTask; }, () => { azure.PollStatus = null; return Task.CompletedTask; }),
            ("operation address", () => { azure.ForeignOperation = true; return Task.CompletedTask; }, () => { azure.ForeignOperation = false; return Task.CompletedTask; }),
            ("storing", () => Sql("ALTER TABLE ImageExtraction ADD CONSTRAINT CK_Synthetic CHECK (1 = 0)"),
                () => Sql("ALTER TABLE ImageExtraction DROP CONSTRAINT CK_Synthetic"))
        })
            await Check(name, async () =>
            {
                await fail();
                await Round();
                Require(azure.Submitted == 2);
                await Round();
                Require(azure.Submitted == 2);
                await Age(TimeSpan.FromMinutes(31));
                await Round();
                Require(azure.Submitted == 3);
                await Age(TimeSpan.FromMinutes(31));
                await Round();
                Require(azure.Submitted == 3);
                // A week of rounds costs little, and no file is given up.
                for (var i = 0; i < 40; i++) { await Age(TimeSpan.FromHours(4)); await Round(); }
                Require(azure.Submitted <= 16);
                await repair();
                await Age(TimeSpan.FromDays(8));
                await Round();
                Require(await Count("Read") == 3);
            });

        // A slow free-tier reading is waited for.
        await Check("slow reading", async () =>
        {
            azure.RunningPolls = 60;
            await Round();
            Require(await Count("Read") == 3 && azure.Submitted == 3);
        });

        // The service says the file is the problem: three sends, no wait for the others.
        await Check("content failure", async () =>
        {
            azure.FailedFile = ("a", "InvalidContent");
            for (var i = 0; i < 6; i++) { await Round(); await Age(TimeSpan.FromDays(8)); }
            Require(azure.Submitted == 5 && await Count("Read") == 2 && await Count("Failed") == 1);
        });

        // A 400 with an unknown code skips that file only, and costs nothing.
        await Check("unknown 400", async () =>
        {
            azure.Odd = ["a"];
            await pipeline.RunAutomatic(default);
            Require(await Count("Read") == 2 && azure.Submitted == 3);
            await pipeline.RunAutomatic(default);
            Require(azure.Submitted == 3);
            await using (var db = Db()) Require(await db.ReceiptSubmissions.SumAsync(s => s.Pages) == 2);
            azure.Odd.Clear();
            await Round();
            Require(await Count("Read") == 3);
        });

        // When every file is answered that way, a round stops after three and waits.
        await Check("only unknown 400", async () =>
        {
            drive.Files = [.. Enumerable.Range(1, 8).Select(i => FakeDrive.Image("a", $"Bon {i}.png") with { Id = "secret-file-" + i })];
            azure.Odd = ["a"];
            await pipeline.RunAutomatic(default);
            await pipeline.RunAutomatic(default);
            Require(azure.Submitted == 3);
        });

        // A download that breaks off without a status skips that file.
        await Check("broken download", async () =>
        {
            drive.Broken = ["secret-file-a"];
            await pipeline.RunAutomatic(default);
            Require(await Count("Read") == 2 && await Count("Pending") == 1);
        });

        // A server error for one file ends that round, but not every round at the same file.
        await Check("erroring download", async () =>
        {
            drive.Erroring = ["secret-file-a"];
            await pipeline.RunAutomatic(default);
            Require(azure.Submitted == 0);
            await pipeline.RunAutomatic(default);
            Require(await Count("Read") == 2 && await Count("Pending") == 1);
        });

        // Several broken files in front do not starve the rest, also without a restart in between.
        await Check("broken downloads in front", async () =>
        {
            drive.Files = [.. Enumerable.Range(1, 4).Select(i => FakeDrive.Image("a", $"Bon {i}.png") with { Id = "secret-file-" + i }),
                FakeDrive.Image("b", "Bon 5.png")];
            drive.Broken = [.. Enumerable.Range(1, 4).Select(i => "secret-file-" + i)];
            await pipeline.RunAutomatic(default);
            Require(await Count("Read") == 0);
            analyzer.Resume();
            await pipeline.RunAutomatic(default);
            Require(await Count("Read") == 1);
        });

        // A lack of memory or disk while converting is not the file's fault.
        await Check("image resources", async () =>
        {
            using var picture = new MagickImage(MagickColors.White, 400, 400);
            drive.Files = [FakeDrive.Raw("t", "Bon.tiff", "image/tiff", picture.ToByteArray(MagickFormat.Tiff))];
            _ = PhotoPreparer.ForAnalysis([1]);
            var (memory, disk) = (ResourceLimits.Memory, ResourceLimits.Disk);
            try
            {
                (ResourceLimits.Memory, ResourceLimits.Disk) = (1, 1);
                await Round();
            }
            finally { (ResourceLimits.Memory, ResourceLimits.Disk) = (memory, disk); }
            Require(await Count("Unsupported") == 0 && await Count("Pending") == 1);
            await Round();
            Require(azure.Submitted == 1);
        });

        if (failures.Count > 0) throw new Exception(string.Join(Environment.NewLine, failures));
    }

}
