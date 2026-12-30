# Schreibt nach einem Fehlschlag ins Protokoll, was in den Fenstern stand, dazu die Bildschirmfotos als Text.
# So lässt sich die Ursache auch ohne das Herunterladen der Dateien finden. Die Daten sind erfunden.
param([Parameter(Mandatory)][string]$Folder)
Add-Type -AssemblyName System.Drawing
foreach ($file in Get-ChildItem "$Folder/fehler-*.txt" -ErrorAction SilentlyContinue) {
    "=== $($file.BaseName)"
    Get-Content $file
}
foreach ($file in Get-ChildItem "$Folder/fehler-*.png" -ErrorAction SilentlyContinue) {
    $big = [System.Drawing.Image]::FromFile($file.FullName)
    $small = [System.Drawing.Bitmap]::new($big, 1100, [int](1100 * $big.Height / $big.Width))
    $bytes = [System.IO.MemoryStream]::new()
    $small.Save($bytes, [System.Drawing.Imaging.ImageFormat]::Jpeg)
    "BILD $($file.BaseName) $([Convert]::ToBase64String($bytes.ToArray()))"
}
"=== bouncer.log"
Get-Content "$Folder/bouncer.log" -Tail 40 -ErrorAction SilentlyContinue
