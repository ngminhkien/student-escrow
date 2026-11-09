# Opens the tunnel SePay uses to reach the local API. Run the backend first (scripts/start-backend.ps1).
#   -Url      your reserved ngrok domain, e.g. abc.ngrok-free.app (keeps the webhook URL stable between runs)
#   -Ngrok    path to ngrok.exe when it is not on PATH
# The authtoken comes from ngrok's own config (ngrok config add-authtoken ...), never from this repo.
param([string] $Url = $env:SEPAY_PUBLIC_HOST, [string] $Ngrok = 'ngrok', [int] $Port = 5180)

$ErrorActionPreference = 'Stop'
$command = Get-Command $Ngrok -ErrorAction SilentlyContinue
if (-not $command) { throw "ngrok not found. Install it or pass -Ngrok 'C:\path\to\ngrok.exe'." }
$policy = Join-Path $PSScriptRoot 'ngrok-policy.yml'
$arguments = @('http', "http://localhost:$Port", '--traffic-policy-file', $policy)
if ($Url) {
    $arguments += @('--url', "https://$($Url -replace '^https?://', '')")
    Write-Host "Webhook URL for SePay: https://$($Url -replace '^https?://', '')/api/payments/sepay/webhook"
    Write-Host "Set Sepay:PublicHost to $($Url -replace '^https?://', '') so the API accepts that host."
} else {
    Write-Host 'No -Url given: ngrok picks a random domain. Copy it into Sepay:PublicHost and the SePay webhook, then restart the backend.'
}
& $command.Source @arguments
exit $LASTEXITCODE
