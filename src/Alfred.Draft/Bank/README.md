# Bank preview

Use [Enable Banking registration](https://enablebanking.com/docs/api/quick-start/) with account information access only. Test in sandbox first. Restricted production requires [linking your accounts](https://enablebanking.com/docs/api/linked-accounts) separately before the owner can initiate consent in Alfred. Check terms and charges before production use.

Register the precise callback for that deployment, for example `https://127.0.0.1:5188/live/bank/callback` for local use if the provider allows it or `https://<test-host>/live/bank/callback` on Azure. Use a user-only local folder outside Git for the downloaded PEM. In PowerShell from the repository root, run:

```powershell
./infra/Set-Bank.ps1 -ApplicationId (Read-Host 'Application ID') -PrivateKeyPath (Read-Host 'Path to private PEM')
```

Launch the local preview from the same shell on loopback port 5188. For Azure use protected settings `Bank__ApplicationId`, `Bank__RedirectUri` and a Key Vault reference for `Bank__PrivateKey` (PEM). Disable request logging that captures query strings in any reverse proxy. Never copy secrets or callback query strings to chat, issues or logs. Local loopback assumes a trusted single-user machine.

Visit `/live/bank`, select the institution as currently listed in the Danish provider directory, then approve only an expected bank redirect. No payments are requested. Consider the bank's consent screen authoritative. A callback requires a matching single-use browser state within ten minutes. The bank consent request asks for one day. The browser's in-memory account view expires after 30 minutes or process restart. Closing the view forgets this local session but does not revoke bank consent. Revoke at the bank if needed. No SQL import, scheduled sync or transaction pagination here. Shows the first page from the past 30 days. Reloading accounts can consume provider quota.

For isolated synthetic browser tests run `npx playwright test --config bank.config.js` in `design/tests` after installing the existing dependencies. The separate test host uses a generated key and a fake HTTP handler and never requests real bank data. Verify desktop and phone callback flows separately before release.
