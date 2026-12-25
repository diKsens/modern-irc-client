# Installiert die gebaute Version, bietet ihr eine neuere an und prüft, ob sie sich beim Beenden aktualisiert.
param([string]$Releases, [string]$Feed, [string]$NewVersion)
$ErrorActionPreference = 'Stop'
$app = "$env:LOCALAPPDATA\ModernIrcClientApp"
$data = "$env:LOCALAPPDATA\ModernIrcClient"

function Wait-For([string]$what, [scriptblock]$condition, [int]$seconds = 60) {
    for ($i = 0; $i -lt $seconds; $i++) { if (& $condition) { Write-Host "OK: $what"; return }; Start-Sleep 1 }
    Get-Content "$app\velopack.log" -Tail 40 -ErrorAction SilentlyContinue
    throw "Nicht erreicht: $what"
}
function Installed-Version { ([xml](Get-Content "$app\current\sq.version" -ErrorAction SilentlyContinue)).package.metadata.version }

New-Item -ItemType Directory -Force $data | Out-Null
@{ UpdateSource = (Resolve-Path $Feed).Path } | ConvertTo-Json | Set-Content "$data\settings.json"

Start-Process (Get-ChildItem "$Releases\*Setup.exe").FullName -ArgumentList '--silent' -Wait
Wait-For 'installiert' { Test-Path "$app\current\IrcClient.exe" }
Write-Host "Installierte Version: $(Installed-Version)"
Get-Process IrcClient -ErrorAction SilentlyContinue | Stop-Process -Force

$process = Start-Process "$app\current\IrcClient.exe" -PassThru
Wait-For 'neue Version geladen' { Get-ChildItem "$app\packages\*$NewVersion*full.nupkg" -ErrorAction SilentlyContinue } 90
Start-Sleep 3
if (-not $process.CloseMainWindow()) { throw 'Das Fenster ließ sich nicht schließen.' }
Wait-For "Version $NewVersion installiert" { (Installed-Version) -eq $NewVersion } 90

# Die Versionsdatei liegt schon bereit, bevor der Updater ganz fertig ist.
Wait-For 'Updater beendet' { -not (Get-Process Update, IrcClient -ErrorAction SilentlyContinue) }
$process = Start-Process "$app\current\IrcClient.exe" -PassThru
Start-Sleep 8
if ($process.HasExited) {
    Write-Host "Exitcode $($process.ExitCode), laufend: $((Get-Process IrcClient, Update -ErrorAction SilentlyContinue).Id)"
    Get-ChildItem "$app\*.log", "$env:TEMP\velopack*.log" -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_; Get-Content $_ -Tail 40 }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-3) } -ErrorAction SilentlyContinue | Select-Object -First 5 | Format-List TimeCreated, ProviderName, Message
    throw 'Die neue Version startet nicht.'
}

# Bildschirmfoto, um das Aussehen unter Windows beurteilen zu können.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bitmap = [System.Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
[System.Drawing.Graphics]::FromImage($bitmap).CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
$bitmap.Save("$PWD\windows.png")
Stop-Process $process -Force
