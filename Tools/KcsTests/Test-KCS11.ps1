$ErrorActionPreference = 'Stop'
# Self-contained protocol smoke test; no KSP/Unity is needed.
$magic = [byte[]](75,67,83,50)
$jpeg = New-Object byte[] 53017
for ($i=0; $i -lt $jpeg.Length; $i++) { $jpeg[$i] = [byte]($i % 251) }
$payloadSize = 1200
$count = [int][Math]::Ceiling($jpeg.Length / [double]$payloadSize)
if ($count -gt 210) { throw 'Protocol maximum violated.' }
$chunks = [byte[][]]::new($count)
for ($i=0; $i -lt $count; $i++) {
    $length = [Math]::Min($payloadSize,$jpeg.Length-$i*$payloadSize)
    $p = New-Object byte[] (12+$length)
    [Array]::Copy($magic,0,$p,0,4)
    $p[4] = 41
    $p[8] = [byte]($i -band 255)
    $p[9] = [byte]($i -shr 8)
    $p[10] = [byte]($count -band 255)
    $p[11] = [byte]($count -shr 8)
    [Array]::Copy($jpeg,$i*$payloadSize,$p,12,$length)
    $chunks[$i] = $p
}
$assembled = New-Object byte[] $jpeg.Length
$position = 0
for ($i=0; $i -lt $count; $i++) {
    $p = $chunks[$i]
    $n = $p.Length - 12
    if ($p.Length -gt 1212 -or $p[0] -ne 75 -or $p[3] -ne 50) { throw 'Invalid chunk header.' }
    [Array]::Copy($p,12,$assembled,$position,$n)
    $position += $n
}
if ($position -ne $jpeg.Length) { throw 'Frame length mismatch.' }
for ($i=0; $i -lt $jpeg.Length; $i++) {
    if ($assembled[$i] -ne $jpeg[$i]) { throw "Frame data mismatch at $i" }
}
Write-Host '[KCS11] PASS: chunk framing, reconstruction, bounded packet size.' -ForegroundColor Green
