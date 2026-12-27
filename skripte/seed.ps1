# Kreira korisnike user0..user10 i po 3 drona u svakoj bazi, pa provjerava stanje.
# Smije se pokrenuti više puta.
param([string]$BaseUrl = "http://localhost:9022")

$ErrorActionPreference = "Stop"

# Odmah poslije deploy-a servisi možda još nisu spremni, zato nekoliko pokušaja.
$pokusaji = 10
for ($i = 1; $i -le $pokusaji; $i++) {
    try {
        Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/seed" -TimeoutSec 60 | Out-Null
        break
    }
    catch {
        if ($i -eq $pokusaji) {
            Write-Host "Seed nije uspio: $($_.Exception.Message)" -ForegroundColor Red
            exit 1
        }
        Write-Host "Servisi još nisu spremni, pokušaj $i/$pokusaji..."
        Start-Sleep -Seconds 3
    }
}

$stanje = Invoke-RestMethod -Uri "$BaseUrl/api/stanje" -TimeoutSec 60

$stanje.accounts | Format-Table userId, balance, blockedTotal, available -AutoSize | Out-String -Width 120 | Write-Host
$stanje.drones | Format-Table droneId, zoneId, baseX, baseY, state -AutoSize | Out-String -Width 120 | Write-Host

$racuni = @($stanje.accounts).Count
$dronovi = @($stanje.drones).Count

if ($racuni -ne 11 -or $dronovi -ne 12) {
    Write-Host "GREŠKA: računa $racuni (treba 11), dronova $dronovi (treba 12)." -ForegroundColor Red
    exit 1
}
Write-Host "OK: 11 računa i 12 dronova." -ForegroundColor Green
