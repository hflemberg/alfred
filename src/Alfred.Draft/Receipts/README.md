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

## Local preview

If organisation policy prohibits keys, use the authenticated Azure site for the Drive preview. Never relax that policy. Only where an existing user-approved key is permitted, run `./infra/Set-ReceiptDrive.ps1 -KeyPath '<private path>' -FolderId '<folder identifier>'` from the repository root. This saves the key and folder in the Windows profile under %LOCALAPPDATA%\Alfred\Drive. Keep it outside Git. Restart the preview, then visit /live/receipts. Keep the local preview on a trusted single-user PC.

The server requests read-only Drive access. Only immediate image children are listed. Up to 24 are shown per page. Short-lived random handles expire after 30 minutes. Reload the page for new links. Only JPEG, PNG, GIF and WebP files up to 16 MiB can be previewed. The preview loads original bytes lazily, without OCR or permanent local storage of the images. Folder membership is checked before every image fetch.

Run synthetic integration checks with `dotnet run --project src/ReceiptChecks`. No Google account is required.
