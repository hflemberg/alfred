// The categories of the Analyse tab, as in the mockup, and the rules that come with the app. Only public chain and
// company names and everyday words belong here: rules about the owner's own shops and people stay in the database.
public static class SpendingCategories
{
    // Not spending. Rules can give these, the owner cannot choose them, and the analysis leaves them out.
    public const long Transfers = 901, Income = 902;
    // Added to the priority of a rule, so transfers win over income, and income over spending.
    public const int TransferPriority = 3000, IncomePriority = 2000, OwnerPriority = 1_000_000;

    // The account is the one the mockup pairs the group with.
    public sealed record Group(long Id, string Name, string Account, (long Id, string Name)[] Items);

    public static readonly Group[] Groups =
    [
        new(1, "Mad & husholdning", "Mad & husholdning", [(101, "Madvarer"), (102, "Rengøringsartikler"), (103, "Husholdning & personlig pleje"), (104, "Café & restaurant")]),
        new(2, "Bolig & faste udgifter", "Budget", [(201, "Realkredit & lån"), (202, "Ejerforening & husleje"), (203, "El, vand & varme"), (204, "Internet & telefon"), (205, "Rengøringshjælp & service"), (206, "Kommune & afgifter")]),
        new(3, "Bil & transport", "Opsparing (bil)", [(301, "Brændstof & opladning"), (302, "Parkering"), (303, "Broer & færger"), (304, "Offentlig transport & taxi"), (305, "Bil: forsikring, afgift & værksted"), (306, "Cykel & løbehjul")]),
        new(4, "Anskaffelser", "Anskaffelser", [(401, "Møbler, indbo & byggemarked"), (402, "Elektronik"), (403, "Tøj, sko & udstyr"), (404, "Børn, legetøj & gaver")]),
        new(5, "Fritid & abonnementer", "Periodiske udg.", [(501, "Streaming & medier"), (502, "Software & onlinetjenester"), (503, "Sport & motion"), (504, "Oplevelser"), (505, "Bøger & kreativitet")]),
        new(6, "Sundhed & forsikring", "Budget", [(601, "Apotek"), (602, "Læge, tandlæge & behandling"), (603, "Forsikringer")]),
        new(7, "Ferie & rejser", "Opsparing (ferie)", [(701, "Fly & overnatning"), (702, "Udgifter på rejsen")]),
        new(8, "Diverse", "Diverse", [(801, "Gebyrer & bøder"), (802, "Medlemskaber & velgørenhed"), (803, "Andet")])
    ];

    public static IEnumerable<Category> Seed() => Groups
        .SelectMany(g => g.Items.Select(i => new Category { CategoryId = i.Id, ParentCategoryId = g.Id, Name = i.Name })
            .Prepend(new Category { CategoryId = g.Id, Name = g.Name }))
        .Append(new Category { CategoryId = Transfers, Name = "Overførsler og opsparing" })
        .Append(new Category { CategoryId = Income, Name = "Indkomst" });

    // Shops whose purchases mix food and household goods.
    public const string Supermarkets = @"\b(netto|f(oe|ø|@)tex|rema ?(1000)?|bilka|meny|lidl|aldi|salling|spar|eurospar|coop|superbrugsen|brugsen|kvickly|daglib)";

    // First match wins: the order gives the priority. Matched against the lower-case merchant text.
    static readonly (long Category, string Pattern)[] Rules =
    [
        (Transfers, @"^(til|fra) (budget|opsparing|mad|anskaffelser|periodiske|diverse|bil|ferie|løn|lån)\b|^lån til\b|^overførsel$|lønoverførsel|børneopsparing"),
        (Income, @"\bløn\b|feriepenge|^rente|overskydende skat"),
        (104, @"mcd(onald)?|burger ?king|\bburger|max bur|sunset boulevard|espresso ?house|starbucks|emmerys|lagkagehuset|joe ?& ?the ?juice|domino|pizz|sushi|restaurant|\bcaf(e|é)|\bbistro|\bgrill|kebab|wolt|just ?eat"),
        (101, Supermarkets + @"|7-eleven|\bbageri|bageren|slagter|supermarked"),
        (103, @"\bmatas\b|\bnormal\b|rituals|søstrene|s(oe)?strene|imerco|kop ?& ?kande|kop og kande|\btedi\b|\bnille\b|renseri"),
        (301, @"circle ?k|\bshell\b|uno-?x|^ok |\bok (amba|benzin)|\bq8\b|\bingo\b|clever|ionity|spirii|e\.on drive|\beon\.dk|tankstation"),
        (302, @"easy ?park|q-?park|apcoa|parkering|parking"),
        (303, @"brobizz|st(o|ø)e?rebae?lt|storebælt|oe?resund|øresund|molslinj|f(ae|æ)rge"),
        (304, @"rejsekort|\bdsb\b|\bmetro\b|\btaxa\b|\btaxi\b|\bbolt\.eu"),
        (305, @"bilforsikring|ejerafgift|motorstyrelsen|\bthansen\b|værksted|autoværksted"),
        (306, @"cykel|bikeshop|\blime\*"),
        (201, @"totalkredit|realkredit|nykredit"),
        (202, @"^e/f\b|ejerforening|husleje"),
        (203, @"\børsted\b|andel energi|\bnorlys\b|vandforsyning|fjernvarme|el aconto"),
        (204, @"yousee|telmore|\boister\b|\bhiper\b|one\.com|\btelia\b|\btelenor\b"),
        (205, @"rengøring|\bcleaning\b"),
        (206, @"kommune|skatteforvaltningen|gældsstyrelsen|skattestyrelsen"),
        (401, @"\bikea\b|\bjysk\b|bauhaus|silvan|jem ?& ?fix|harald nyborg|biltema|flügger|flugger|plantorama"),
        (402, @"elgiganten|proshop|\bpower\b"),
        (403, @"magasin|\bsport24\b|intersport|\bhm\b|h&m|zalando|boozt|uniqlo|tk ?maxx"),
        (404, @"\bbr\b|br\.dk|legekæden|legetøj|legetoej"),
        (501, @"netflix|viaplay|disney|\bhbo\b|spotify|youtube|podimo|\btv ?2\b|apple\.com|politiken|prime video"),
        (502, @"openai|chatgpt|anthropic|claude|google|microsoft"),
        (503, @"puregym|\bsats\b|fitness|\bpadel\b"),
        (504, @"nordisk film|biograf|cinemaxx|tivoli|lalandia|legoland|billetnet|ticketmaster"),
        (505, @"bog ?& ?id|boghandel|bibliotek"),
        (601, @"apote(k|q)"),
        (602, @"tandlæge|tandl(ae|æ)ge|psykolog|\bklinik"),
        (603, @"forsikring|sygeforsikring|\bfalck\b|topdanmark|\btryg\b|codan"),
        (701, @"ryanair|norwegian|\bsas\b|booking\.com|airbnb|\bhotel\b|camping"),
        (801, @"gebyr|provision|overtræk"),
        (802, @"kræftens bekæmpelse|dansk røde kors|fagforening")
    ];

    public static IEnumerable<CategoryRule> BuiltinRules() => Rules.Select((rule, i) => new CategoryRule
    {
        CategoryRuleId = i + 1, CategoryId = rule.Category, Source = CategoryRule.Builtin, Pattern = rule.Pattern,
        Priority = rule.Category == Transfers ? TransferPriority : rule.Category == Income ? IncomePriority : 1000 - i
    });
}
