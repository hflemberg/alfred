using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

// The budget as the owner's workbook: one sheet, names in A–C, one column a month, then Pr. år and Pr. md.
// Written and read with the framework's zip and XML classes. docs/budget-excel.md has the rules.
public static partial class BudgetWorkbook
{
    static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace Package = "http://schemas.openxmlformats.org/package/2006/relationships";
    static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "Maj", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dec"];
    const string Prefix = "Udgifter - ", Monthly = "Mdl. Overførsel", TransferRow = "Overførsel", RestRow = "Rest fra forrige md.",
        AvailableRow = "Balance (start md.)", TotalHeading = "Total", TotalRow = "Udgifter i alt", ClosingRow = "Balance (slut md.)",
        Extra = "Difference";
    // cellXfs of styles.xml
    const int Plain = 0, Title = 1, Amount = 2, Bold = 3, Header = 4, GreyBold = 5, Grey = 6, GreyAmount = 7;
    // Far more than the owner's sheet; a file beyond this is not it.
    const int MostRows = 2000, LargestPart = 8_000_000;

    static string Column(int number) => number <= 26 ? ((char)('A' + number - 1)).ToString() : Column((number - 1) / 26) + Column((number - 1) % 26 + 1);

    // ---- writing ----

    public static byte[] Write(int year, YearInput input)
    {
        var sections = input.Sections ?? [];
        var costs = input.Costs ?? [];
        var parts = costs.Where(c => c.Parent != null).ToLookup(c => c.Parent!.Value);
        decimal Value(CostInput cost, int month) => parts[cost.Id].Any()
            ? parts[cost.Id].Sum(part => Value(part, month)) : cost.Amounts?.GetValueOrDefault(month) ?? 0;
        decimal? At(Dictionary<int, decimal>? values, int month) => values != null && values.TryGetValue(month, out var n) ? n : null;
        // From the first month with any amount to December.
        var first = Enumerable.Range(1, 12).FirstOrDefault(m => At(input.Transfer, m) is not (null or 0) || At(input.Known, m) is not (null or 0)
            || costs.Where(c => c.Parent == null).Sum(c => Value(c, m)) != 0, 1);
        var count = 13 - first;
        string At_(int month, int row) => Column(4 + month - first) + row;
        var lastMonth = Column(3 + count);
        var sumEnd = Column(4 + count);
        var (perYear, perMonth) = (Column(5 + count), Column(6 + count));
        var rows = new SortedDictionary<int, (List<XElement> Cells, bool Part, bool After)>();

        (List<XElement> Cells, bool Part, bool After) Row(int number)
        {
            if (!rows.TryGetValue(number, out var row)) rows[number] = row = ([], false, false);
            return row;
        }
        void Put(string column, int number, int style, params object[] content) =>
            Row(number).Cells.Add(new XElement(Main + "c", new XAttribute("r", column + number), new XAttribute("s", style), content));
        void Text(string column, int number, string text, int style = Plain) => Put(column, number, style, new XAttribute("t", "inlineStr"),
            new XElement(Main + "is", new XElement(Main + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Clean(text))));
        void Figure(string column, int number, decimal value, string? formula = null, int style = Amount) => Put(column, number, style,
            formula == null ? null! : new XElement(Main + "f", formula), new XElement(Main + "v", value.ToString(CultureInfo.InvariantCulture)));
        void Heading(int number, string name)
        {
            Text("A", number, name, GreyBold);
            for (var column = 2; column <= 6 + count; column++) Put(Column(column), number, column < 4 ? Grey : GreyAmount);
        }
        // Pr. år and Pr. md. of a row whose months are written.
        void Sums(int number, IEnumerable<decimal> values)
        {
            var total = values.Sum();
            Figure(perYear, number, total, $"SUM(D{number}:{sumEnd}{number})");
            Figure(perMonth, number, decimal.Round(total / count, 10), $"SUM(D{number}:{lastMonth}{number})/{count}");
        }

        Text("A", 1, "Budget " + year, Title);
        var standard = At(input.Transfer, 12) ?? 0;
        Text("B", 3, Monthly);
        Figure("D", 3, standard);
        for (var month = first; month <= 12; month++) Text(Column(4 + month - first), 5, Months[month - 1], Header);
        Text("A", 6, "Konto - Balance", Bold);
        Text("B", 7, TransferRow);
        Text("B", 8, RestRow);
        Text("B", 10, AvailableRow);
        Text(perYear, 11, "Pr. år", Header);
        Text(perMonth, 11, "Pr. md.", Header);

        var number = 13;
        var lines = new List<int>();
        var spent = new decimal[13];
        foreach (var section in sections)
        {
            Heading(number++, section.Name!.StartsWith(Prefix, StringComparison.Ordinal) ? section.Name : Prefix + section.Name);
            var after = false;
            foreach (var cost in costs.Where(c => c.Section == section.Id && c.Parent == null))
            {
                var row = number++;
                lines.Add(row);
                var own = parts[cost.Id].ToList();
                Text("B", row, cost.Name!);
                if (after) rows[row] = rows[row] with { After = true };
                for (var month = first; month <= 12; month++)
                {
                    var value = Value(cost, month);
                    spent[month] += value;
                    if (own.Count > 0) Figure(Column(4 + month - first), row, value, $"SUM({At_(month, row + 1)}:{At_(month, row + own.Count)})");
                    else if (cost.Amounts?.ContainsKey(month) == true) Figure(Column(4 + month - first), row, value);
                }
                Sums(row, Enumerable.Range(first, count).Select(m => Value(cost, m)));
                foreach (var part in own)
                {
                    var at = number++;
                    Text("C", at, part.Name!);
                    rows[at] = rows[at] with { Part = true };
                    for (var month = first; month <= 12; month++)
                        if (part.Amounts?.ContainsKey(month) == true) Figure(Column(4 + month - first), at, Value(part, month));
                    Sums(at, Enumerable.Range(first, count).Select(m => Value(part, m)));
                }
                after = own.Count > 0;
            }
            if (after) { Row(number); rows[number] = rows[number] with { After = true }; }
            number++;
        }

        Heading(number++, TotalHeading);
        var totalRow = number++;
        var closingRow = number;
        Text("B", totalRow, TotalRow);
        Text("B", closingRow, ClosingRow);
        // The lines only, so parts are counted once, through their line.
        var ranges = new List<(int From, int To)>();
        foreach (var line in lines)
            if (ranges.Count > 0 && ranges[^1].To == line - 1) ranges[^1] = (ranges[^1].From, line);
            else ranges.Add((line, line));
        var left = input.Opening ?? 0;
        for (var month = first; month <= 12; month++)
        {
            var column = Column(4 + month - first);
            var transfer = At(input.Transfer, month);
            if (month == 12) Figure(column, 7, standard, "$D$3");
            else if (transfer != null) Figure(column, 7, transfer.Value);
            var known = At(input.Known, month);
            var rest = known ?? left;
            // The first column has no month before it, so what is carried into it is a typed figure.
            if (known != null || month == first && rest != 0) Figure(column, 8, rest);
            else if (month > first) Figure(column, 8, rest, Column(3 + month - first) + closingRow);
            var available = rest + (month == 12 ? standard : transfer ?? 0);
            Figure(column, 10, available, $"SUM({column}7:{column}8)");
            // SUM takes at most 255 arguments, so very long lists are summed in groups.
            var terms = ranges.Select(r => r.From == r.To ? column + r.From : $"{column}{r.From}:{column}{r.To}").Chunk(250)
                .Select(chunk => $"SUM({string.Join(",", chunk)})").DefaultIfEmpty("0");
            Figure(column, totalRow, spent[month], string.Join("+", terms));
            left = available + spent[month];
            Figure(column, closingRow, left, $"{column}10+{column}{totalRow}");
        }
        Sums(totalRow, Enumerable.Range(first, count).Select(m => spent[m]));

        var sheet = new XElement(Main + "worksheet",
            new XElement(Main + "sheetViews", new XElement(Main + "sheetView", new XAttribute("workbookViewId", 0))),
            new XElement(Main + "sheetFormatPr", new XAttribute("defaultRowHeight", 15), new XAttribute("outlineLevelRow", 1)),
            new XElement(Main + "cols", Width(1, 1, "2.42578125"), Width(2, 2, "2.85546875"), Width(3, 3, "32.5703125"),
                Width(4, 6 + count, "15.140625")),
            new XElement(Main + "sheetData", rows.Select(r => new XElement(Main + "row", new XAttribute("r", r.Key),
                r.Value.Part ? new object[] { new XAttribute("hidden", 1), new XAttribute("outlineLevel", 1) } : [],
                r.Value.After ? new XAttribute("collapsed", 1) : null!,
                r.Value.Cells.OrderBy(c => ColumnOf((string)c.Attribute("r")!))))),
            new XElement(Main + "conditionalFormatting", new XAttribute("sqref", $"D7:{perMonth}{closingRow}"),
                Rule(0, 1, "AND(ISNUMBER(D7),D7>0)"), Rule(1, 2, "D7<0")),
            new XElement(Main + "pageMargins", new XAttribute("left", "0.7"), new XAttribute("right", "0.7"), new XAttribute("top", "0.75"),
                new XAttribute("bottom", "0.75"), new XAttribute("header", "0.3"), new XAttribute("footer", "0.3")));

        var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, XElement root)
            {
                using var stream = zip.CreateEntry(name).Open();
                new XDocument(root).Save(stream);
            }
            const string kind = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
            Add("[Content_Types].xml", new XElement(Types + "Types",
                new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new[] { ("/xl/workbook.xml", "sheet.main"), ("/xl/worksheets/sheet1.xml", "worksheet"), ("/xl/styles.xml", "styles") }
                    .Select(x => new XElement(Types + "Override", new XAttribute("PartName", x.Item1), new XAttribute("ContentType", kind + x.Item2 + "+xml")))));
            Add("_rels/.rels", new XElement(Package + "Relationships", Relation("rId1", "officeDocument", "xl/workbook.xml")));
            Add("xl/_rels/workbook.xml.rels", new XElement(Package + "Relationships",
                Relation("rId1", "worksheet", "worksheets/sheet1.xml"), Relation("rId2", "styles", "styles.xml")));
            Add("xl/workbook.xml", new XElement(Main + "workbook", new XAttribute(XNamespace.Xmlns + "r", Office),
                new XElement(Main + "sheets", new XElement(Main + "sheet", new XAttribute("name", "Budget " + year),
                    new XAttribute("sheetId", 1), new XAttribute(Office + "id", "rId1"))),
                new XElement(Main + "calcPr", new XAttribute("fullCalcOnLoad", 1))));
            Add("xl/styles.xml", Styles());
            Add("xl/worksheets/sheet1.xml", sheet);
        }
        return result.ToArray();
    }

    // XML cannot hold most control characters.
    static string Clean(string text) => new([.. text.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c))]);
    static int ColumnOf(string at) => at.TakeWhile(char.IsLetter).Aggregate(0, (sum, c) => sum * 26 + c - 'A' + 1);
    static XElement Width(int from, int to, string width) => new(Main + "col", new XAttribute("min", from), new XAttribute("max", to),
        new XAttribute("width", width), new XAttribute("customWidth", 1));
    static XElement Rule(int format, int priority, string formula) => new(Main + "cfRule", new XAttribute("type", "expression"),
        new XAttribute("dxfId", format), new XAttribute("priority", priority), new XElement(Main + "formula", formula));
    static XElement Relation(string id, string type, string target) => new(Package + "Relationship", new XAttribute("Id", id),
        new XAttribute("Type", Office.NamespaceName + "/" + type), new XAttribute("Target", target));

    static XElement Styles()
    {
        XElement List(string name, params object[] items) => new(Main + name, new XAttribute("count", items.Length), items);
        XElement Font(int size, bool bold) => new(Main + "font", bold ? new XElement(Main + "b") : null,
            new XElement(Main + "sz", new XAttribute("val", size)), new XElement(Main + "name", new XAttribute("val", "Calibri")));
        XElement Solid(string colour, bool conditional = false) => new(Main + "fill", new XElement(Main + "patternFill",
            conditional ? null : new XAttribute("patternType", "solid"), new XElement(Main + "fgColor", new XAttribute("rgb", colour)),
            new XElement(Main + "bgColor", new XAttribute("rgb", colour))));
        XElement Pattern(string type) => new(Main + "fill", new XElement(Main + "patternFill", new XAttribute("patternType", type)));
        XElement Format(int number, int font, int fill) => new(Main + "xf", new XAttribute("numFmtId", number), new XAttribute("fontId", font),
            new XAttribute("fillId", fill), new XAttribute("borderId", 0), new XAttribute("xfId", 0),
            new XAttribute("applyNumberFormat", 1), new XAttribute("applyFont", 1), new XAttribute("applyFill", 1));
        return new(Main + "styleSheet",
            List("fonts", Font(11, false), Font(18, true), Font(11, true)),
            List("fills", Pattern("none"), Pattern("gray125"), Solid("FFF2F2F2")),
            List("borders", new XElement(Main + "border")),
            List("cellStyleXfs", new XElement(Main + "xf")),
            // Number format 4 is #,##0.00.
            List("cellXfs", Format(0, 0, 0), Format(0, 1, 0), Format(4, 0, 0), Format(0, 2, 0), Format(4, 2, 0), Format(0, 2, 2), Format(0, 0, 2), Format(4, 0, 2)),
            List("cellStyles", new XElement(Main + "cellStyle", new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0))),
            List("dxfs", new XElement(Main + "dxf", Solid("FFE2EFD9", true)), new XElement(Main + "dxf", Solid("FFFBE4D5", true))));
    }

    // ---- reading ----

    sealed record Cell(string Text, decimal? Number, bool Formula);

    // The first sheet as a year, or null when it is not built like the budget sheet. Nothing is logged.
    public static YearInput? Read(Stream file)
    {
        try { return Parse(Sheet(file)); }
        catch (Exception e) when (e is InvalidDataException or XmlException or FormatException or OverflowException or ArgumentException
            or InvalidOperationException or NullReferenceException or KeyNotFoundException or NotSupportedException) { return null; }
    }

    static YearInput? Parse(SortedDictionary<int, Dictionary<int, Cell>> rows)
    {
        Cell? At(int row, int column) => rows.TryGetValue(row, out var cells) && cells.TryGetValue(column, out var cell) ? cell : null;
        string Text(int row, int column) => At(row, column)?.Text.Trim() ?? "";
        // The header row holds the month names in a row, ending in December.
        var header = rows.Keys.FirstOrDefault(r => rows[r].Values.Any(c => c.Text == "Dec"));
        if (header == 0) return null;
        var columns = new Dictionary<int, int>();
        var december = rows[header].First(c => c.Value.Text == "Dec").Key;
        for (var month = 12; month >= 1 && Text(header, december - (12 - month)) == Months[month - 1]; month--) columns[month] = december - (12 - month);
        bool Has(string label) => rows.Values.Any(r => r.Values.Any(c => c.Text.Trim() == label));
        // The balance rows stand first and the totals last, so a cost may be called the same without confusing them.
        int Labelled(string label) => rows.Keys.First(r => Text(r, 2) == label);
        if (!Has("Pr. år") || !Has("Pr. md.")) return null;
        var (transferRow, restRow) = (Labelled(TransferRow), Labelled(RestRow));
        var totalRow = rows.Keys.Last(r => Text(r, 2) == TotalRow);
        if (!rows.Keys.Any(r => r > totalRow && Text(r, 2) == ClosingRow)) return null;

        static decimal Kroner(decimal n) => decimal.Round(n, 2, MidpointRounding.AwayFromZero);
        Dictionary<int, decimal> Figures(int row, bool typedOnly = false) => columns
            .Where(c => At(row, c.Value) is { Number: not null } cell && !(typedOnly && cell.Formula))
            .ToDictionary(c => c.Key, c => Kroner(At(row, c.Value)!.Number!.Value));
        var transfer = Figures(transferRow);
        var known = Figures(restRow, typedOnly: true);

        var sections = new List<SectionInput>();
        var costs = new List<CostInput>();
        var lines = new List<(CostInput Line, List<CostInput> Parts)>();
        List<(CostInput Line, List<CostInput> Parts)>? section = null;
        var done = new List<List<(CostInput Line, List<CostInput> Parts)>>();
        foreach (var row in rows.Keys.Where(r => r > restRow && r < totalRow))
        {
            var (heading, name, part) = (Text(row, 1), Text(row, 2), Text(row, 3));
            var amounts = Figures(row);
            if (heading.StartsWith(Prefix, StringComparison.Ordinal))
            {
                sections.Add(new(Guid.NewGuid(), heading[Prefix.Length..].Trim()));
                done.Add(section = []);
            }
            else if (heading == TotalHeading) section = null;
            else if (section != null && name != "") section.Add((new(Guid.NewGuid(), sections[^1].Id, null, name, amounts), []));
            else if (section is { Count: > 0 } && part != "")
                section[^1].Parts.Add(new(Guid.NewGuid(), sections[^1].Id, section[^1].Line.Id, part, amounts));
            // A figure on a row that is no line would be lost. The balance row above the sections is not one of them.
            else if (sections.Count > 0 && amounts.Count > 0) return null;
        }
        if (sections.Count == 0) return null;
        foreach (var (line, parts) in done.SelectMany(x => x))
        {
            if (parts.Count == 0) { costs.Add(line); continue; }
            // Parts hold the line's figures. What the line says beyond them is a part of its own.
            var rest = line.Amounts!.Select(a => (a.Key, Value: a.Value - parts.Sum(p => p.Amounts!.GetValueOrDefault(a.Key))))
                .Where(a => a.Value != 0).ToDictionary(a => a.Key, a => a.Value);
            costs.Add(line with { Amounts = [] });
            costs.AddRange(parts);
            if (rest.Count > 0) costs.Add(new(Guid.NewGuid(), line.Section, line.Id, Extra, rest));
        }
        var result = new YearInput(0, null, transfer, known, sections, costs, Replaced: true);
        return BudgetStore.IsWhole(2000, result) ? result : null;
    }

    static SortedDictionary<int, Dictionary<int, Cell>> Sheet(Stream file)
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        XDocument? Part(string name)
        {
            var entry = zip.GetEntry(name);
            if (entry == null) return null;
            // A small file that unpacks to something huge is refused while it is read.
            using var packed = entry.Open();
            var plain = new MemoryStream();
            var buffer = new byte[81920];
            for (int read; (read = packed.Read(buffer)) > 0;)
            {
                if (plain.Length + read > LargestPart) throw new InvalidDataException();
                plain.Write(buffer, 0, read);
            }
            plain.Position = 0;
            using var xml = XmlReader.Create(plain, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(xml);
        }
        var workbook = Part("xl/workbook.xml") ?? throw new InvalidDataException();
        var first = (string)workbook.Descendants(Main + "sheet").First().Attribute(Office + "id")!;
        var target = (string)Part("xl/_rels/workbook.xml.rels")!.Descendants(Package + "Relationship")
            .Single(r => (string)r.Attribute("Id")! == first).Attribute("Target")!;
        var shared = Part("xl/sharedStrings.xml")?.Root!.Elements(Main + "si")
            .Select(si => string.Concat(si.Descendants(Main + "t").Where(t => t.Parent!.Name != Main + "rPh").Select(t => t.Value))).ToList() ?? [];
        var sheet = Part(target.StartsWith('/') ? target[1..] : "xl/" + target) ?? throw new InvalidDataException();

        var rows = new SortedDictionary<int, Dictionary<int, Cell>>();
        foreach (var c in sheet.Descendants(Main + "sheetData").Elements(Main + "row").Elements(Main + "c"))
        {
            var at = Reference().Match((string?)c.Attribute("r") ?? "");
            if (!at.Success) throw new InvalidDataException();
            var row = int.Parse(at.Groups[2].Value, CultureInfo.InvariantCulture);
            var type = (string?)c.Attribute("t");
            var value = c.Element(Main + "v")?.Value;
            var text = type == "s" ? shared[int.Parse(value!, CultureInfo.InvariantCulture)]
                : type == "inlineStr" ? string.Concat(c.Descendants(Main + "t").Select(t => t.Value))
                : type == "str" ? value ?? "" : "";
            decimal? number = type is null or "n" && value != null
                ? (decimal)double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture) : null;
            if (text == "" && number == null) continue;
            if (!rows.TryGetValue(row, out var cells))
            {
                if (rows.Count >= MostRows) throw new InvalidDataException();
                rows[row] = cells = [];
            }
            cells[ColumnOf(at.Groups[1].Value)] = new(text, number, c.Element(Main + "f") != null);
        }
        return rows;
    }

    [GeneratedRegex("^([A-Z]{1,3})([1-9][0-9]{0,6})$")]
    private static partial Regex Reference();
}
