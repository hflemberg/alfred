# Alfred draft host

This .NET 10 host serves [one app](../docs/preview.md#one-app) in the layout of the design mockup, and version status at /health. It only runs with a database: without `Alfred__Database` it stops at startup. Run from the repository root with .NET 10 SDK, SQL Server LocalDB and Node 22+.

```powershell
dotnet publish src/Alfred.Draft -c Release -o artifacts/host
dotnet publish src/Alfred.Local -c Release -o artifacts/local
node --test src/host.test.mjs
dotnet run --project src/Local.Tests
$env:Alfred__Database = 'Server=(localdb)\MSSQLLocalDB;Database=Alfred;Integrated Security=true'
dotnet artifacts/host/Alfred.Draft.dll --migrate true
dotnet artifacts/host/Alfred.Draft.dll --local-draft true --urls http://127.0.0.1:5187
```

The app fetches charge points from clever.dk when it starts and they are due; and [McDonald's restaurants](../docs/restaurants.md) from their public sources; set `ChargePoints__Refresh=false` to stop both. The map's [search](../docs/place-search.md) goes to Photon unless `Search__Url` says otherwise. `dotnet run --project src/Car.Tests` checks the jobs and the search.

Open http://127.0.0.1:5187 and stop with Ctrl+C. Local mode accepts only loopback connections. Never expose it via a proxy or tunnel. For development, run the same arguments after `dotnet run --project src/Alfred.Draft --`.

App Service must require single-tenant Microsoft Entra sign-in via Easy Auth for every route, with ALFRED_OWNER_ID set to the permitted user object ID. Only the App Service authentication layer may supply identity headers. Never set WEBSITE_SITE_NAME on another host. The test suite simulates these headers and does not prove a live sign-in. See [App Service identity headers](https://learn.microsoft.com/en-us/azure/app-service/configure-authentication-user-identities).

`dotnet run --project src/Analysis.Tests` checks categorisation and the figures of the [Analyse tab](../docs/data-model.md#analysis-of-spending).

`dotnet run --project src/Aula.Tests` checks the [Aula connection](../docs/aula.md) against a stand-in; no test contacts Aula. Set `Aula__Refresh=false` to stop the job.

Run the [design regression suite](../design/tests/README.md) separately. The host test checks the owner guard, the content security policy and the redirects.
