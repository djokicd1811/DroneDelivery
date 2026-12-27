# Izaziva otkaz koraka 1-4 i provjerava da su kompenzacije sve vratile.
# Traži testni režim (TestMode=true) i prethodno pokrenut seed.ps1.
param([string]$BaseUrl = "http://localhost:9022", [string]$User = "user1")

$ErrorActionPreference = "Stop"
$greske = 0

function Get-Korisnik { Invoke-RestMethod "$BaseUrl/api/orders?user=$User" }

foreach ($korak in 1..4) {
    $prije = Get-Korisnik
    $headers = @{ "Idempotency-Key" = "komp-$([guid]::NewGuid())"; "X-Fail-Step" = "$korak" }
    $body = @{ userId = $User; x = 4; y = 3 } | ConvertTo-Json
    try {
        $id = (Invoke-RestMethod -Method Post "$BaseUrl/api/orders" -Headers $headers -ContentType "application/json" -Body $body).orderId
    }
    catch {
        Write-Host "Narudžba nije primljena. Da li je TestMode=true? $($_.Exception.Message)" -ForegroundColor Red
        exit 1
    }

    foreach ($i in 1..60) {
        Start-Sleep -Seconds 1
        $s = Invoke-RestMethod "$BaseUrl/api/sagas/$id"
        if ($s.saga.step -eq "Finished") { break }
    }

    $poslije = Get-Korisnik
    $narudzba = $poslije.orders | Where-Object { $_.orderId -eq $id }
    $dronovi = @((Invoke-RestMethod "$BaseUrl/api/stanje").drones | Where-Object { $_.activeOrderId -eq $id }).Count
    $slotovi = @($s.slots).Count
    $stanjeNarudzbe = if ($narudzba) { $narudzba.state } else { "nije kreirana" }

    Write-Host "`n--- Otkaz koraka $korak ---"
    Write-Host "Saga:     $($s.saga.step), $($s.saga.finalState), razlog: $($s.saga.reason), pokušaj: $($s.saga.attempt)"
    Write-Host "Narudžba: $stanjeNarudzbe"
    Write-Host "Račun:    stanje $($prije.account.balance) -> $($poslije.account.balance), blokirano $($prije.account.blockedTotal) -> $($poslije.account.blockedTotal)"
    Write-Host "Zauzeto:  dronova $dronovi, slotova $slotovi"

    if ($s.saga.step -eq "Finished" -and $s.saga.finalState -eq "Rejected" -and $dronovi -eq 0 -and $slotovi -eq 0 -and
        [math]::Round($poslije.account.balance - $prije.account.balance, 2) -eq 0 -and
        [math]::Round($poslije.account.blockedTotal - $prije.account.blockedTotal, 2) -eq 0) {
        Write-Host "OK" -ForegroundColor Green
    }
    else {
        Write-Host "GREŠKA" -ForegroundColor Red
        $greske++
    }
}
exit $greske
