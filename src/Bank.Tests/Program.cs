using System.Security.Cryptography;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
using var key = RSA.Create(2048);
builder.Configuration["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem();
builder.Configuration["Bank:ApplicationId"] = Guid.NewGuid().ToString();
builder.Configuration["Bank:RedirectUri"] = "http://127.0.0.1:53217/live/bank/callback";
var app = builder.Build();
app.MapBankRoutes(new FakeProvider());
app.Run("http://127.0.0.1:53217");

sealed class FakeProvider : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
    {
        if(req.Headers.Authorization?.Scheme != "Bearer") throw new Exception();
        var body = req.Content == null ? default : JsonSerializer.Deserialize<JsonElement>(await req.Content.ReadAsStringAsync(token));
        object response = req.RequestUri!.AbsolutePath switch {
            "/aspsps" => new { aspsps = new[]{new {name="Testbank",country="DK"}} },
            "/auth" => new { url="https://enablebanking.com/mock?state="+body.GetProperty("state").GetString() },
            "/sessions" when body.GetProperty("code").GetString()=="demo" =>
                new { accounts = new[]{ new {uid="secret-uid",name="Budget <Test>"} } },
            "/accounts/secret-uid/balances" => new {balances=new[]{new {balance_type="CLBD", balance_amount=new {amount="1000.20",currency="DKK"}}}},
            "/accounts/secret-uid/transactions" => new { transactions=new[]{new {booking_date="2026-01-02",remittance_information=new[]{"Testbutik"},credit_debit_indicator="DBIT",transaction_amount=new{amount="12.34",currency="DKK"}}}},
            _ => throw new Exception()
        };
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=JsonContent.Create(response)};
    }
}
