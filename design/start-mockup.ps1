# Serves this folder on http://localhost:8765/ and opens the mockup. The map tiles need a web address.
#   .\design\start-mockup.ps1          start hidden, if not already running, and open the browser
#   .\design\start-mockup.ps1 -Stop    stop the server
# Needs Python. Answers this PC only.
param([switch]$Stop)
$ErrorActionPreference = 'Stop'
$port = 8765
$running = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
if ($Stop) {
    $running | ForEach-Object { Stop-Process -Id $_.OwningProcess -Confirm:$false }
    return
}
if (-not $running) {
    Start-Process python -WindowStyle Hidden -ArgumentList '-m', 'http.server', $port, '--bind', '127.0.0.1', '--directory', "`"$PSScriptRoot`""
}
Start-Process "http://localhost:$port/"
