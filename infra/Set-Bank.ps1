[CmdletBinding()]
param(
    [Parameter(Mandatory)][Guid]$ApplicationId,
    [Parameter(Mandatory)][string]$PrivateKeyPath
)
$ErrorActionPreference = 'Stop'
$file = Get-Item -LiteralPath $PrivateKeyPath
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if ($file.PSIsContainer -or $file.FullName.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Keep the private PEM file outside the repository.'
}
$env:Bank__ApplicationId = $ApplicationId.ToString()
$env:Bank__PrivateKeyPath = $file.FullName
$env:Bank__RedirectUri = 'https://127.0.0.1:5188/live/bank/callback'
if (!$env:Alfred__Database) { $env:Alfred__Database = 'Server=(localdb)\MSSQLLocalDB;Database=Alfred;Integrated Security=true' }
Write-Host 'In this PowerShell session, create or update the database with: dotnet run --project src/Alfred.Draft -- --migrate true'
Write-Host 'Then start the local preview in the same session to use the bank configuration.'
