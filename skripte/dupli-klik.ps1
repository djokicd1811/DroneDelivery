# Šalje istu narudžbu 100 puta istovremeno sa istim Idempotency-Key.
# Očekivano: jedna narudžba i jedna naplata. Prije toga pokrenuti seed.ps1.
param([string]$BaseUrl = "http://localhost:9022", [string]$User = "user10")

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http

function Get-Korisnik { Invoke-RestMethod "$BaseUrl/api/orders?user=$User" }

$prije = Get-Korisnik
$kljuc = "dupli-$([guid]::NewGuid())"
$body = @{ userId = $User; x = 3; y = 2 } | ConvertTo-Json

$http = New-Object System.Net.Http.HttpClient
$zahtjevi = foreach ($i in 1..100) {
    $r = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, "$BaseUrl/api/orders")
    $r.Headers.Add("Idempotency-Key", $kljuc)
    $r.Content = New-Object System.Net.Http.StringContent($body, [System.Text.Encoding]::UTF8, "application/json")
    $http.SendAsync($r)
}

$idevi = @()
$neuspjelih = 0
foreach ($z in $zahtjevi) {
    try {
        $odgovor = $z.GetAwaiter().GetResult()
        if ($odgovor.IsSuccessStatusCode) {
            $idevi += ($odgovor.Content.ReadAsStringAsync().Result | ConvertFrom-Json).orderId
        }
        else { $neuspjelih++ }
    }
    catch { $neuspjelih++ }
}
$razliciti = @($idevi | Sort-Object -Unique)
Write-Host "Uspješnih odgovora: $($idevi.Count), neuspjelih: $neuspjelih, različitih orderId: $($razliciti.Count)"
if ($razliciti.Count -ne 1) { Write-Host "GREŠKA" -ForegroundColor Red; exit 1 }

# Čeka da narudžba bude naplaćena (dron poleti) ili odbijena.
foreach ($i in 1..180) {
    Start-Sleep -Seconds 1
    $poslije = Get-Korisnik
    $n = $poslije.orders | Where-Object { $_.orderId -eq $razliciti[0] }
    if ($n -and $n.state -in "InFlight", "Delivered", "Rejected", "Cancelled") { break }
}

$novih = @($poslije.orders).Count - @($prije.orders).Count
$skinuto = $prije.account.balance - $poslije.account.balance
Write-Host "Novih narudžbi: $novih, stanje: $($n.state) $($n.reason)"
Write-Host "Naplaćeno: $($n.chargedAmount) €, skinuto sa računa: $skinuto €"

if ($novih -eq 1 -and $n.state -in "InFlight", "Delivered" -and [math]::Round($skinuto - $n.price, 2) -eq 0) {
    Write-Host "OK: jedna narudžba, jedna naplata." -ForegroundColor Green
}
else {
    Write-Host "GREŠKA (ako je razlog 'nema slobodnog drona', sačekaj povratak dronova i ponovi)." -ForegroundColor Red
    exit 1
}
