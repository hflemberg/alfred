# Receipts

## Azure test

Use the App Service system-assigned managed identity. A dedicated, single-tenant Entra API registration supplies a unique application ID URI. There is no client secret. Configure a Google Cloud workload identity pool with a tenant-specific OIDC issuer and exactly that audience. Map `google.subject` to `assertion.oid`, restrict the provider condition to the test managed identity object ID and grant only that subject `roles/iam.workloadIdentityUser` on a dedicated Google service account. Give the service account Viewer access to the receipt folder only, without domain delegation or Google Cloud project roles. Enable Drive, IAM Service Account Credentials and Security Token Service APIs.

Set the following protected App Service settings:

- `ALFRED_DRIVE_FOLDER` holds the folder ID used until the owner chooses another under Indstillinger.
- `ALFRED_DRIVE_AZURE_RESOURCE` is the Entra application ID URI.
- `ALFRED_DRIVE_WIF_AUDIENCE` uses `//iam.googleapis.com/projects/PROJECT_NUMBER/locations/global/workloadIdentityPools/POOL_ID/providers/PROVIDER_ID`.
- `ALFRED_DRIVE_SERVICE_ACCOUNT` is the restricted account email.

Azure provides the identity endpoint and header. The host exchanges the identity token at Google STS, then requests a short-lived Drive read-only token. It never writes tokens to disk. Preserve the system identity and all settings on redeployment. Changing the identity requires changing the Google provider condition and principal grant. Remove the grant and folder share when testing ends.

See [App Service identity](https://learn.microsoft.com/en-us/azure/app-service/overview-managed-identity), [Google federation](https://cloud.google.com/iam/docs/workload-identity-federation-with-other-clouds), [STS](https://cloud.google.com/iam/docs/reference/sts/rest/v1/TopLevel/token) and [service account impersonation](https://cloud.google.com/iam/docs/reference/credentials/rest/v1/projects.serviceAccounts/generateAccessToken).

## Imported receipts

`/kvitteringer` shows the accepted receipts and `/kvitteringer/uidentificerede` the other files. The import, the reading status and the direct folder view (`/kvitteringer/drev`) are under Indstillinger.

The settings list every folder the service account can see; to add one, share it with the account as Viewer. The choice is saved in `ReceiptSetting.FolderId` (empty means the configured folder) and only a folder from the list is accepted. Receipts, pictures and matches from earlier folders stay; new pictures come from the chosen folder, and each picture is fetched only if it is still in the folder it was imported from. Removing the share makes those pictures unavailable.

- **Hent billedliste fra Drev** stores one reference per file revision of every image and PDF. It downloads no file. A rename updates the name. A new revision replaces the old row, keeps its readings and suspends the receipt's review state and bank link.
- Reading is off by default. It needs `ALFRED_DOCUMENT_ENDPOINT`, `ALFRED_RECEIPT_ANALYSIS=enabled` and the app's managed identity, so it never runs locally. When on, a background round every 15 minutes imports the folder and reads waiting files, oldest first. A file the service says it cannot read is sent at most three times automatically; its page still has a send button.
- With the setting off the round sends and downloads nothing. It still groups and matches what has already been read.
- JPEG and PNG up to 4 MB are sent without being encoded again. Location, camera data, comments and anything appended after the picture are removed first; a rotated photo is turned upright and re-encoded. PDFs keep their metadata.
- Pictures a browser cannot show are converted to at most 1600 pixels, one at a time, and cached in memory (32 MB, 30 minutes unused).
- Larger pictures and HEIC, TIFF, BMP, GIF and WebP are converted to JPEG under 4 MB (Magick.NET). The original on Drive is not changed. A file over 100 MB cannot be fetched. A multi-page TIFF is read as its first page.
- PDFs are sent as they are, at most 4 MB. The free tier reads two pages; a longer PDF says so and waits for the owner.
- Calls are at least two seconds apart and `Retry-After` pauses them. `ALFRED_RECEIPT_MONTHLY_LIMIT` (default 450, at most 500) caps pages per UTC month, counted in `ReceiptSubmission`. A page counts when Azure accepts the request (202), also if reading then fails. A request that was never accepted does not count toward the limit, even in the rare case of a timeout after Azure took it. Calls made outside the app are not counted.
- A failure that is not about one file (sign-in, network, 401, 403, 404, 429, 5xx) ends the round. Rounds then wait 30 minutes, doubling up to six hours; a 429 waits as long as `Retry-After` says. The send button still works during the longer wait.
- A result is waited for up to five minutes.
- A reading that Azure accepted but that gave no result (status failed, time-out, result request refused, unexpected result address, not stored) costs its pages. After two in a row, rounds wait 30 minutes, doubling up to a day, also across restarts (`ReceiptSubmission.Result`). A successful reading ends the wait. No file is given up for this: after three lost readings it is tried once a week.
- A file that cannot be fetched or converted (also for lack of memory or disk), or that gets a 400 with an unknown code, waits 30 minutes, doubling up to a day, while the others are read. Three such files in a row end the round. A restart forgets these waits.
- The raw result is kept with the file's reading. It is then deleted from Document Intelligence. A failed deletion is logged with its status code or error type only; the service removes results after 24 hours.

## Grouping and matching

A complete reading that adds up becomes a receipt by itself. Photos that share at least two lines at their boundary, agree on store, date and total and add up together become one receipt. Everything else stays unidentified with its reason, and the owner combines it, except that a single photo held only for its lines is accepted and matched when the bank confirms its total and date. A photo accepted that way is not combined with later pictures by itself, and a second identical photo makes the link ambiguous. On a receipt the owner can reorder, take a photo out, dissolve it, correct its values and set or remove its bank posting. Forms carry the revision they were shown for; an older one is refused. Typed values are never replaced by a reading. The owner's bank link survives reordering, correcting and taking a photo out. Dissolving remembers the values and link, and they return when exactly the same files are combined again. A removed match stays removed. Automatic links are judged again every round and withdrawn when another receipt or posting makes them ambiguous. The rules are in [the data model](../../../docs/data-model.md#owner-decisions-2026-12-23).

Run the checks with `dotnet run --project src/Receipt.Tests` (SQL Server LocalDB, synthetic data).

## Local preview

If organisation policy prohibits keys, use the authenticated Azure site for the Drive preview. Never relax that policy. Only where an existing user-approved key is permitted, run `./infra/Set-ReceiptDrive.ps1 -KeyPath '<private path>' -FolderId '<folder identifier>'` from the repository root. This saves the key and folder in the Windows profile under %LOCALAPPDATA%\Alfred\Drive. Keep it outside Git. The app needs a database as [described for the host](../../README.md). Restart it, then visit /indstillinger. Keep the local preview on a trusted single-user PC.

The server requests read-only Drive access. The folder view lists the images and PDFs directly in the chosen folder, up to 24 per page. Short-lived random handles expire after 30 minutes. Reload the page for new links. Folder membership is checked before every picture fetch.

Run synthetic integration checks with `dotnet run --project src/ReceiptChecks`. No Google account is required.
