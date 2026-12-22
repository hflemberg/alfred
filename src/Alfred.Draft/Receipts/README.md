# Receipt preview

Enable the Drive API in a personal Google Cloud project. Create a dedicated service account without project roles, domain delegation or billing. Give the service account Viewer access only to the receipt folder. Protect its JSON key outside the repository. Never paste the key in chat or commit it.

Run from repository root in PowerShell, replacing the private values locally.

```powershell
./infra/Set-ReceiptDrive.ps1 -KeyPath '<private path>' -FolderId '<folder identifier>'
```

This saves the key and folder in the current Windows profile under %LOCALAPPDATA%\Alfred\Drive. Remove any spare downloaded copy. Restart the preview, then visit /live/receipts. Keep the local preview on a trusted single-user PC. For the authenticated Azure test app, run the script again with -PublishTest and no other arguments. It merges the settings into the App Service configuration without printing them. Base64 encodes the key for transport only. Treat App Service settings access as access to the private key. Use Key Vault before production. Revoke the key and folder share when testing ends.

The server requests read-only Drive access. Only immediate image children are listed. Up to 24 are shown per page. Short-lived random handles expire after 30 minutes. Reload the page for new links. Only JPEG, PNG, GIF and WebP files up to 16 MiB can be previewed. The preview loads original bytes lazily, without OCR or permanent local storage of the images. Folder membership is checked before every image fetch.

Run synthetic integration checks with `dotnet run --project src/ReceiptChecks`. No Google account is required.
