# Receipt preview

## Azure test

Use the App Service system-assigned managed identity. A dedicated, single-tenant Entra API registration supplies a unique application ID URI. There is no client secret. Configure a Google Cloud workload identity pool with a tenant-specific OIDC issuer and exactly that audience. Map `google.subject` to `assertion.oid`, restrict the provider condition to the test managed identity object ID and grant only that subject `roles/iam.workloadIdentityUser` on a dedicated Google service account. Give the service account Viewer access to the receipt folder only, without domain delegation or Google Cloud project roles. Enable Drive, IAM Service Account Credentials and Security Token Service APIs.

Set the following protected App Service settings:

- `ALFRED_DRIVE_FOLDER` holds the folder ID.
- `ALFRED_DRIVE_AZURE_RESOURCE` is the Entra application ID URI.
- `ALFRED_DRIVE_WIF_AUDIENCE` uses `//iam.googleapis.com/projects/PROJECT_NUMBER/locations/global/workloadIdentityPools/POOL_ID/providers/PROVIDER_ID`.
- `ALFRED_DRIVE_SERVICE_ACCOUNT` is the restricted account email.

Azure provides the identity endpoint and header. The host exchanges the identity token at Google STS, then requests a short-lived Drive read-only token. It never writes tokens to disk. Preserve the system identity and all settings on redeployment. Changing the identity requires changing the Google provider condition and principal grant. Remove the grant and folder share when testing ends.

See [App Service identity](https://learn.microsoft.com/en-us/azure/app-service/overview-managed-identity), [Google federation](https://cloud.google.com/iam/docs/workload-identity-federation-with-other-clouds), [STS](https://cloud.google.com/iam/docs/reference/sts/rest/v1/TopLevel/token) and [service account impersonation](https://cloud.google.com/iam/docs/reference/credentials/rest/v1/projects.serviceAccounts/generateAccessToken).

## Imported receipts

With a database configured, `/live/receipts` lists imported images and the direct folder view moves to `/live/receipts/drive`.

- **Hent billedliste fra Drev** stores one reference per file revision. It downloads no image. Repeating it adds nothing. A rename updates the name. A new revision replaces the old row, keeps its readings and suspends the receipt's review state and bank link. Files removed from the folder keep their rows.
- Reading is off by default. It needs `ALFRED_DOCUMENT_ENDPOINT`, `ALFRED_RECEIPT_ANALYSIS=enabled` and the app's managed identity, so it never runs locally. Each image then needs its own ticked confirmation. There is no background or bulk processing.
- One JPEG or PNG of at most 4 MB is sent at a time, with at least two seconds between calls. A `Retry-After` pauses further sends. `ALFRED_RECEIPT_MONTHLY_LIMIT` (default 450, at most 500) caps submissions per UTC month, counted in `ReceiptSubmission`. A call that Azure rejects, throttles or fails to read still counts, because it left the server. Only images stopped before sending are not counted. Calls made outside the app are not counted.
- The raw result, store, date, total and lines are stored as an unconfirmed one-photo receipt. The result is then deleted from Document Intelligence. A failed deletion is logged with its status code or error type only; the service removes results after 24 hours.

Run the checks with `dotnet run --project src/Receipt.Tests` (SQL Server LocalDB, synthetic data).

## Local preview

If organisation policy prohibits keys, use the authenticated Azure site for the Drive preview. Never relax that policy. Only where an existing user-approved key is permitted, run `./infra/Set-ReceiptDrive.ps1 -KeyPath '<private path>' -FolderId '<folder identifier>'` from the repository root. This saves the key and folder in the Windows profile under %LOCALAPPDATA%\Alfred\Drive. Keep it outside Git. Restart the preview, then visit /live/receipts. Keep the local preview on a trusted single-user PC.

The server requests read-only Drive access. Only immediate image children are listed. Up to 24 are shown per page. Short-lived random handles expire after 30 minutes. Reload the page for new links. Only JPEG, PNG, GIF and WebP files up to 16 MiB can be previewed. The preview loads original bytes lazily, without OCR or permanent local storage of the images. Folder membership is checked before every image fetch.

Run synthetic integration checks with `dotnet run --project src/ReceiptChecks`. No Google account is required.
