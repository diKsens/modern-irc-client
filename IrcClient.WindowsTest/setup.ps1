# Baut die beiden Testserver (Ergo und den Bouncer) und legt ein Zertifikat für localhost an.
# Nur für den Build-Rechner gedacht: Das Zertifikat wird dem ganzen Rechner als vertrauenswürdig eingetragen.
param([Parameter(Mandatory)][string]$Bouncer, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (-not $env:CI) { throw 'Nur im Build ausführen.' }
New-Item -ItemType Directory -Force $Out | Out-Null

# Fester Stand von Ergo (2.19.3). Go prüft den Inhalt gegen seine öffentliche Prüfsummen-Datenbank.
$ergo = 'github.com/ergochat/ergo@v1.2.1-0.20261228183425-615568de4eee'
$source = (go mod download -json $ergo | ConvertFrom-Json).Dir
Push-Location $source
go build -o "$Out\ergo.exe" .
Pop-Location

openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj /CN=localhost -addext 'subjectAltName=DNS:localhost,IP:127.0.0.1' `
    -keyout "$Out\privkey.pem" -out "$Out\fullchain.pem"
Import-Certificate -FilePath "$Out\fullchain.pem" -CertStoreLocation Cert:\LocalMachine\Root | Out-Null

dotnet publish "$Bouncer\src\ModernIrcBouncer.csproj" -c Release -o "$Out\bouncer"
