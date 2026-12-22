# Alfred draft host

This temporary .NET 10 host packages the synthetic interactive design at /, version status at /health, and [owner connections](../docs/preview.md#owner-connections) under /live. Run from the repository root with .NET 10 SDK and Node 22+.

```powershell
dotnet publish src/Alfred.Draft -c Release -o artifacts/host
node --test src/host.test.mjs
dotnet artifacts/host/Alfred.Draft.dll --local-draft true --urls http://127.0.0.1:5187
```

Open http://127.0.0.1:5187 and stop with Ctrl+C. Local mode accepts only loopback connections. Never expose it via a proxy or tunnel. For development, run the same arguments after `dotnet run --project src/Alfred.Draft --`.

App Service must require single-tenant Microsoft Entra sign-in via Easy Auth for every route, with ALFRED_OWNER_ID set to the permitted user object ID. Only the App Service authentication layer may supply identity headers. Never set WEBSITE_SITE_NAME on another host. The test suite simulates these headers and does not prove a live sign-in. See [App Service identity headers](https://learn.microsoft.com/en-us/azure/app-service/configure-authentication-user-identities).

Run the [design regression suite](../design/tests/README.md) separately. The host test checks the delivered page byte-for-byte against the same source.
