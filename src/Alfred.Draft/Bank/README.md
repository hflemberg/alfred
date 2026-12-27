# Bank connection

Use [Enable Banking registration](https://enablebanking.com/docs/api/quick-start/) with account information access only. Test in sandbox first. Restricted production requires [linking your accounts](https://enablebanking.com/docs/api/linked-accounts) separately before the owner can initiate consent in Alfred. Check terms and charges before production use.

Register the precise callback for that deployment, for example `https://127.0.0.1:5188/live/bank/callback` for local use if the provider allows it or `https://<test-host>/live/bank/callback` on Azure. Use a user-only local folder outside Git for the downloaded PEM. In PowerShell from the repository root, run:

```powershell
./infra/Set-Bank.ps1 -ApplicationId (Read-Host 'Application ID') -PrivateKeyPath (Read-Host 'Path to private PEM')
```

The script also points `Alfred__Database` at LocalDB; migrate it, then launch the local preview from the same shell on loopback port 5188. For Azure use protected settings `Bank__ApplicationId`, `Bank__RedirectUri` and a Key Vault reference for `Bank__PrivateKey` (PEM). Disable request logging that captures query strings in any reverse proxy. Never copy secrets or callback query strings to chat, issues or logs. Local loopback assumes a trusted single-user machine.

Open `/indstillinger`, select the institution as listed in the Danish provider directory, then approve only an expected bank redirect. No payments are requested. Consider the bank's consent screen authoritative. A callback requires a matching single-use browser state within ten minutes.

## Saved connection

The consent is stored and accounts, balances and booked transactions are imported into SQL.

- The provider session is encrypted with ASP.NET Data Protection. Its key ring lives in SQL, wrapped by the Key Vault key in `Alfred__DataProtectionKey` on Azure and by Windows DPAPI locally.
- Alfred asks for the longest consent the bank offers, at most 180 days. The accounts and the start page show a renewal notice from 14 days before expiry and after expiry or revocation, linking to the settings. Only the owner's Forny samtykke action there starts a new authorization.
- A background job checks every five minutes and synchronizes each connection every 24 hours, using a database lease. Missed runs coalesce into one. Failures retry after six hours and keep saved data.
- "Opdater" on the account list fetches at once, under the same lease, and says per bank what happened: new data, already running, refused for too many calls, rejected, failed, or that consent has expired, with a Forny samtykke button. A successful fetch is not repeated for one minute. Data calls carry the owner's `Psu-*` headers (public IP address, user agent and accept headers), which [tells the bank the owner is present](https://enablebanking.com/docs/faq/), so they do not count against the four unattended fetches a day many banks allow. Background runs send none, and neither does a run without a public caller address, such as local use. A bank that requires a header a browser does not send gets the call as an unattended one.
- An account's default name is the provider's `details` (the account description, set by the account holder or the bank), else `product` (the kind of account, often the same for many), else `name` (the holder), followed by the last four digits of the IBAN. It is read at each consent. Enable Banking has [no separate field for a nickname](https://enablebanking.com/docs/api/reference/), and whether a bank puts the owner's own name in `details` is the bank's choice. The owner's own names and groups are stored apart and survive every consent.
- Accounts are matched on the provider's identification hash, or another hash it lists for the account, and transactions on `entry_reference`, so renewal and replay do not duplicate rows. Rows without a reference are matched on their content and their order among identical rows. A bank that later rewrites such a row would produce a duplicate.
- Every consent asks for the long history (`strategy=longest`, no `date_from`, so the [provider picks the earliest date](https://enablebanking.com/docs/faq/)) until one import succeeds. This includes renewals of accounts that already have saved history. The bank returns what it has without reporting a shortened period, and many banks give only 90 days once about an hour has passed. An import that runs later is flagged as possibly short, unless complete saved history overlaps those 90 days.
- A long history can be thousands of pages. The import extends its lease between pages, retries a passing page error twice and stops after 10,000 pages. If it fails part way, for example on a rate limit, the rows already read are saved and the long fetch is repeated on the next run, which may by then get less.
- The callback waits up to 20 seconds. A longer import continues after the redirect while the bank page says that postings are being fetched. A restart during it means the next run starts over.
- After a long pause the bank may refuse the incremental period. Alfred then takes the last 89 days and records the hole.
- Rows that cannot be read or use another currency than the account are left out and counted. The account page shows the count, and the next consent reads everything again. A run where no row can be read fails and does not move the synchronization point.
- A failed bank request logs exception type, provider status and error code only.
- Pending items are not imported. Category rules are not applied yet. There is no in-app disconnect. Revoke at the bank to stop access.

Local use with LocalDB:

```powershell
$env:Alfred__Database = 'Server=(localdb)\MSSQLLocalDB;Database=Alfred;Integrated Security=true'
dotnet run --project src/Alfred.Draft -- --migrate true
```

## Tests

`dotnet run --project src/DataChecks` needs SQL Server LocalDB. In `design/tests` run `npx playwright test --config import.config.js` for the connection. It uses a generated key and a fake HTTP handler and never request real bank data.
