using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

// The workbook that is exported and read back. Made-up names and figures only.
static class WorkbookChecks
{
    static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Workbook check failed: " + check); }

    public static YearInput Example()
    {
        Guid home = Guid.NewGuid(), other = Guid.NewGuid(), loan = Guid.NewGuid();
        Dictionary<int, decimal> All(decimal n) => Enumerable.Range(5, 8).ToDictionary(m => m, _ => n);
        return new(0, 1000m, new() { [5] = 500m, [6] = 500m, [12] = 700m }, new() { [6] = 250m },
            [new(home, "Bolig"), new(other, "Diverse & <andet>")],
            [new(loan, home, null, "Lån", []), new(Guid.NewGuid(), home, loan, "Afdrag", new() { [5] = -100m, [7] = -100.25m }),
             new(Guid.NewGuid(), home, loan, "Renter", All(-50m)), new(Guid.NewGuid(), home, null, "Internet", All(-299m)),
             new(Guid.NewGuid(), other, null, "Tom linje", []), new(Guid.NewGuid(), other, null, "Nul", new() { [8] = 0m })]);
    }

    // What the figures are, without ids.
    static string Figures(YearInput year)
    {
        static string Months(Dictionary<int, decimal>? values) => string.Join(" ", (values ?? []).OrderBy(x => x.Key).Select(x => x.Key + ":" + x.Value.ToString("0.00")));
        var costs = year.Costs!.ToDictionary(c => c.Id);
        var sections = year.Sections!.ToDictionary(s => s.Id, s => s.Name);
        return string.Join("\n", year.Costs!.Select(c => sections[c.Section] + "/" + (c.Parent is { } p ? costs[p].Name + "/" : "") + c.Name + " " + Months(c.Amounts)));
    }

    public static void Run()
    {
        var input = Example();
        var bytes = BudgetWorkbook.Write(2026, input);
        var sheet = Part(bytes, "xl/worksheets/sheet1.xml");
        var cells = sheet.Descendants(Main + "c").ToDictionary(c => (string)c.Attribute("r")!);
        string Formula(string at) => cells[at].Element(Main + "f")?.Value ?? "";
        decimal Number(string at) => cells.TryGetValue(at, out var c) && c.Element(Main + "v") is { } v ? decimal.Parse(v.Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        string Text(string at) => cells.TryGetValue(at, out var c) ? c.Value : "";
        var labels = cells.Where(c => Regex.IsMatch(c.Key, "^[ABC][0-9]+$") && c.Value.Value != "").ToDictionary(c => c.Value.Value, c => int.Parse(c.Key[1..]));

        // May to December, then Pr. år and Pr. md. over the eight months.
        Require(Text("D5") == "Maj" && Text("K5") == "Dec" && Text("M11") == "Pr. år" && Text("N11") == "Pr. md.");
        Require(Number("D3") == 700m && Formula("K7") == "$D$3" && Formula("E7") == "");
        // Parts are counted once: the total names the lines, never their parts.
        var total = labels["Udgifter i alt"];
        var summed = Regex.Matches(Formula("D" + total), "[A-Z]+([0-9]+)(?::[A-Z]+([0-9]+))?").SelectMany(m => Enumerable.Range(int.Parse(m.Groups[1].Value),
            int.Parse(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value) - int.Parse(m.Groups[1].Value) + 1)).ToHashSet();
        Require(summed.Contains(labels["Lån"]) && summed.Contains(labels["Internet"]) && !summed.Contains(labels["Afdrag"]) && !summed.Contains(labels["Renter"]));
        Require(Number("D" + total) == -449m && Number("F" + total) == -449.25m);
        Require(Formula("D" + labels["Lån"]) == $"SUM(D{labels["Afdrag"]}:D{labels["Renter"]})");
        Require(Formula("N" + labels["Internet"]) == $"SUM(D{labels["Internet"]}:K{labels["Internet"]})/8" && Number("N" + labels["Internet"]) == -299m);
        // Balances are formulas; June's typed balance is a typed figure.
        Require(Formula("D10") == "SUM(D7:D8)" && Number("D8") == 1000m && Formula("E8") == "" && Number("E8") == 250m && Formula("F8") == "E" + (total + 1));
        Require(Formula("D" + (total + 1)) == $"D10+D{total}" && Number("D" + (total + 1)) == 1051m);
        var hidden = sheet.Descendants(Main + "row").Where(r => (string?)r.Attribute("hidden") == "1" && (string?)r.Attribute("outlineLevel") == "1").Select(r => (int)r.Attribute("r")!).ToList();
        Require(hidden.SequenceEqual([labels["Afdrag"], labels["Renter"]]));
        Require(sheet.Descendants(Main + "cfRule").Count() == 2 && Part(bytes, "xl/styles.xml").ToString().Contains("FFF2F2F2"));
        Require(Part(bytes, "xl/workbook.xml").Descendants(Main + "sheet").Count() == 1);

        // Read back: the same sections, lines, parts and amounts.
        var read = BudgetWorkbook.Read(new MemoryStream(bytes))!;
        Require(read != null && read.Replaced && read.Revision == 0);
        Require(Figures(read!) == Figures(input));
        Require(read!.Transfer![5] == 500m && read.Transfer[12] == 700m);
        // The first balance is a typed figure in the workbook, so it comes back as one.
        Require(read.Known!.Count == 2 && read.Known[5] == 1000m && read.Known[6] == 250m);
        Require(Figures(BudgetWorkbook.Read(new MemoryStream(BudgetWorkbook.Write(2026, read)))!) == Figures(input));

        // A typed figure on a line with parts that differs from them becomes a part of its own,
        // and parts that a total counts a second time are still counted once.
        var changed = Edit(bytes, x =>
        {
            var cell = x.Descendants(Main + "c").Single(c => (string)c.Attribute("r")! == "E" + labels["Lån"]);
            cell.Element(Main + "f")!.Remove();
            cell.Element(Main + "v")!.Value = "-80";
            var july = x.Descendants(Main + "c").Single(c => (string)c.Attribute("r")! == "F" + total).Element(Main + "f")!;
            july.Value = july.Value.Replace("SUM(", $"SUM(F{labels["Afdrag"]},");
        });
        var typed = BudgetWorkbook.Read(new MemoryStream(changed))!;
        var parts = typed.Costs!.Where(c => c.Parent != null).ToList();
        Require(parts.Select(c => c.Name).SequenceEqual(["Afdrag", "Renter", "Difference"]));
        Require(parts[2].Amounts!.Single() is { Key: 6, Value: -30m });
        Require(parts.Sum(c => c.Amounts!.GetValueOrDefault(7)) == -150.25m);

        // Anything built another way is refused.
        Require(BudgetWorkbook.Read(new MemoryStream(Encoding.UTF8.GetBytes("not a workbook"))) == null);
        Require(BudgetWorkbook.Read(new MemoryStream(Edit(bytes, x => x.Descendants(Main + "row").Single(r => (int)r.Attribute("r")! == total).Remove()))) == null);
        Require(BudgetWorkbook.Read(new MemoryStream(Edit(bytes, x => x.Descendants(Main + "c").Single(c => (string)c.Attribute("r")! == "M11").Remove()))) == null);
        // A figure on a row without a name would be lost.
        Require(BudgetWorkbook.Read(new MemoryStream(Edit(bytes, x => x.Descendants(Main + "c").Single(c => (string)c.Attribute("r")! == "B" + labels["Internet"]).Remove()))) == null);
    }

    static XDocument Part(byte[] bytes, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        using var stream = zip.GetEntry(name)!.Open();
        return XDocument.Load(stream);
    }

    static byte[] Edit(byte[] bytes, Action<XDocument> change)
    {
        var copy = new MemoryStream();
        copy.Write(bytes);
        using (var zip = new ZipArchive(copy, ZipArchiveMode.Update, leaveOpen: true))
        {
            const string name = "xl/worksheets/sheet1.xml";
            var entry = zip.GetEntry(name)!;
            XDocument sheet;
            using (var stream = entry.Open()) sheet = XDocument.Load(stream);
            change(sheet);
            entry.Delete();
            using var written = zip.CreateEntry(name).Open();
            sheet.Save(written);
        }
        return copy.ToArray();
    }
}
