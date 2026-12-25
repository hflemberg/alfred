using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class Analysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Pattern",
                table: "CategoryRule",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(400)",
                oldMaxLength: 400);

            migrationBuilder.AlterColumn<long>(
                name: "CategoryId",
                table: "CategoryRule",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "CategoryRule",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.InsertData(
                table: "Category",
                columns: new[] { "CategoryId", "IsRetired", "Name", "ParentCategoryId" },
                values: new object[,]
                {
                    { 1L, false, "Mad & husholdning", null },
                    { 2L, false, "Bolig & faste udgifter", null },
                    { 3L, false, "Bil & transport", null },
                    { 4L, false, "Anskaffelser", null },
                    { 5L, false, "Fritid & abonnementer", null },
                    { 6L, false, "Sundhed & forsikring", null },
                    { 7L, false, "Ferie & rejser", null },
                    { 8L, false, "Diverse", null },
                    { 901L, false, "Overførsler og opsparing", null },
                    { 902L, false, "Indkomst", null },
                    { 101L, false, "Madvarer", 1L },
                    { 102L, false, "Rengøringsartikler", 1L },
                    { 103L, false, "Husholdning & personlig pleje", 1L },
                    { 104L, false, "Café & restaurant", 1L },
                    { 201L, false, "Realkredit & lån", 2L },
                    { 202L, false, "Ejerforening & husleje", 2L },
                    { 203L, false, "El, vand & varme", 2L },
                    { 204L, false, "Internet & telefon", 2L },
                    { 205L, false, "Rengøringshjælp & service", 2L },
                    { 206L, false, "Kommune & afgifter", 2L },
                    { 301L, false, "Brændstof & opladning", 3L },
                    { 302L, false, "Parkering", 3L },
                    { 303L, false, "Broer & færger", 3L },
                    { 304L, false, "Offentlig transport & taxi", 3L },
                    { 305L, false, "Bil: forsikring, afgift & værksted", 3L },
                    { 306L, false, "Cykel & løbehjul", 3L },
                    { 401L, false, "Møbler, indbo & byggemarked", 4L },
                    { 402L, false, "Elektronik", 4L },
                    { 403L, false, "Tøj, sko & udstyr", 4L },
                    { 404L, false, "Børn, legetøj & gaver", 4L },
                    { 501L, false, "Streaming & medier", 5L },
                    { 502L, false, "Software & onlinetjenester", 5L },
                    { 503L, false, "Sport & motion", 5L },
                    { 504L, false, "Oplevelser", 5L },
                    { 505L, false, "Bøger & kreativitet", 5L },
                    { 601L, false, "Apotek", 6L },
                    { 602L, false, "Læge, tandlæge & behandling", 6L },
                    { 603L, false, "Forsikringer", 6L },
                    { 701L, false, "Fly & overnatning", 7L },
                    { 702L, false, "Udgifter på rejsen", 7L },
                    { 801L, false, "Gebyrer & bøder", 8L },
                    { 802L, false, "Medlemskaber & velgørenhed", 8L },
                    { 803L, false, "Andet", 8L }
                });

            migrationBuilder.InsertData(
                table: "CategoryRule",
                columns: new[] { "CategoryRuleId", "CategoryId", "IsActive", "Pattern", "Priority", "Revision", "Source" },
                values: new object[,]
                {
                    { 1L, 901L, true, "^(til|fra) (budget|opsparing|mad|anskaffelser|periodiske|diverse|bil|ferie|løn|lån)\\b|^lån til\\b|^overførsel$|lønoverførsel|børneopsparing", 3000, 1, "Builtin" },
                    { 2L, 902L, true, "\\bløn\\b|feriepenge|^rente|overskydende skat", 2000, 1, "Builtin" },
                    { 3L, 104L, true, "mcd(onald)?|burger ?king|\\bburger|max bur|sunset boulevard|espresso ?house|starbucks|emmerys|lagkagehuset|joe ?& ?the ?juice|domino|pizz|sushi|restaurant|\\bcaf(e|é)|\\bbistro|\\bgrill|kebab|wolt|just ?eat", 998, 1, "Builtin" },
                    { 4L, 101L, true, "\\b(netto|f(oe|ø|@)tex|rema ?(1000)?|bilka|meny|lidl|aldi|salling|spar|eurospar|coop|superbrugsen|brugsen|kvickly|daglib)|7-eleven|\\bbageri|bageren|slagter|supermarked", 997, 1, "Builtin" },
                    { 5L, 103L, true, "\\bmatas\\b|\\bnormal\\b|rituals|søstrene|s(oe)?strene|imerco|kop ?& ?kande|kop og kande|\\btedi\\b|\\bnille\\b|renseri", 996, 1, "Builtin" },
                    { 6L, 301L, true, "circle ?k|\\bshell\\b|uno-?x|^ok |\\bok (amba|benzin)|\\bq8\\b|\\bingo\\b|clever|ionity|spirii|e\\.on drive|\\beon\\.dk|tankstation", 995, 1, "Builtin" },
                    { 7L, 302L, true, "easy ?park|q-?park|apcoa|parkering|parking", 994, 1, "Builtin" },
                    { 8L, 303L, true, "brobizz|st(o|ø)e?rebae?lt|storebælt|oe?resund|øresund|molslinj|f(ae|æ)rge", 993, 1, "Builtin" },
                    { 9L, 304L, true, "rejsekort|\\bdsb\\b|\\bmetro\\b|\\btaxa\\b|\\btaxi\\b|\\bbolt\\.eu", 992, 1, "Builtin" },
                    { 10L, 305L, true, "bilforsikring|ejerafgift|motorstyrelsen|\\bthansen\\b|værksted|autoværksted", 991, 1, "Builtin" },
                    { 11L, 306L, true, "cykel|bikeshop|\\blime\\*", 990, 1, "Builtin" },
                    { 12L, 201L, true, "totalkredit|realkredit|nykredit", 989, 1, "Builtin" },
                    { 13L, 202L, true, "^e/f\\b|ejerforening|husleje", 988, 1, "Builtin" },
                    { 14L, 203L, true, "\\børsted\\b|andel energi|\\bnorlys\\b|vandforsyning|fjernvarme|el aconto", 987, 1, "Builtin" },
                    { 15L, 204L, true, "yousee|telmore|\\boister\\b|\\bhiper\\b|one\\.com|\\btelia\\b|\\btelenor\\b", 986, 1, "Builtin" },
                    { 16L, 205L, true, "rengøring|\\bcleaning\\b", 985, 1, "Builtin" },
                    { 17L, 206L, true, "kommune|skatteforvaltningen|gældsstyrelsen|skattestyrelsen", 984, 1, "Builtin" },
                    { 18L, 401L, true, "\\bikea\\b|\\bjysk\\b|bauhaus|silvan|jem ?& ?fix|harald nyborg|biltema|flügger|flugger|plantorama", 983, 1, "Builtin" },
                    { 19L, 402L, true, "elgiganten|proshop|\\bpower\\b", 982, 1, "Builtin" },
                    { 20L, 403L, true, "magasin|\\bsport24\\b|intersport|\\bhm\\b|h&m|zalando|boozt|uniqlo|tk ?maxx", 981, 1, "Builtin" },
                    { 21L, 404L, true, "\\bbr\\b|br\\.dk|legekæden|legetøj|legetoej", 980, 1, "Builtin" },
                    { 22L, 501L, true, "netflix|viaplay|disney|\\bhbo\\b|spotify|youtube|podimo|\\btv ?2\\b|apple\\.com|politiken|prime video", 979, 1, "Builtin" },
                    { 23L, 502L, true, "openai|chatgpt|anthropic|claude|google|microsoft", 978, 1, "Builtin" },
                    { 24L, 503L, true, "puregym|\\bsats\\b|fitness|\\bpadel\\b", 977, 1, "Builtin" },
                    { 25L, 504L, true, "nordisk film|biograf|cinemaxx|tivoli|lalandia|legoland|billetnet|ticketmaster", 976, 1, "Builtin" },
                    { 26L, 505L, true, "bog ?& ?id|boghandel|bibliotek", 975, 1, "Builtin" },
                    { 27L, 601L, true, "apote(k|q)", 974, 1, "Builtin" },
                    { 28L, 602L, true, "tandlæge|tandl(ae|æ)ge|psykolog|\\bklinik", 973, 1, "Builtin" },
                    { 29L, 603L, true, "forsikring|sygeforsikring|\\bfalck\\b|topdanmark|\\btryg\\b|codan", 972, 1, "Builtin" },
                    { 30L, 701L, true, "ryanair|norwegian|\\bsas\\b|booking\\.com|airbnb|\\bhotel\\b|camping", 971, 1, "Builtin" },
                    { 31L, 801L, true, "gebyr|provision|overtræk", 970, 1, "Builtin" },
                    { 32L, 802L, true, "kræftens bekæmpelse|dansk røde kors|fagforening", 969, 1, "Builtin" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 102L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 702L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 803L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 1L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 2L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 3L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 4L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 5L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 6L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 7L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 8L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 9L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 10L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 11L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 12L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 13L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 14L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 15L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 16L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 17L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 18L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 19L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 20L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 21L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 22L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 23L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 24L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 25L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 26L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 27L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 28L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 29L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 30L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 31L);

            migrationBuilder.DeleteData(
                table: "CategoryRule",
                keyColumn: "CategoryRuleId",
                keyValue: 32L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 101L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 103L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 104L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 201L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 202L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 203L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 204L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 205L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 206L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 301L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 302L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 303L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 304L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 305L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 306L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 401L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 402L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 403L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 404L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 501L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 502L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 503L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 504L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 505L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 601L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 602L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 603L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 701L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 801L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 802L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 901L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 902L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 1L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 2L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 3L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 4L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 5L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 6L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 7L);

            migrationBuilder.DeleteData(
                table: "Category",
                keyColumn: "CategoryId",
                keyValue: 8L);

            migrationBuilder.DropColumn(
                name: "Source",
                table: "CategoryRule");

            migrationBuilder.AlterColumn<string>(
                name: "Pattern",
                table: "CategoryRule",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(2000)",
                oldMaxLength: 2000);

            migrationBuilder.AlterColumn<long>(
                name: "CategoryId",
                table: "CategoryRule",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}
